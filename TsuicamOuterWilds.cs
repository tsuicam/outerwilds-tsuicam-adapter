// tsuicam adapter for Outer Wilds + NomaiVR (OWML mod).
// Adds one extra Unity camera at the tsuicam panel pose, renders it to 1920x1080 and sends it via Spout2
// ("tsuicam") through TsuicamKit.

using System.Collections;
using System.IO;
using System.Reflection;
using Tsuicam.Kit;
using OWML.ModHelper;
using UnityEngine;

namespace Tsuicam.OuterWilds
{
    public class TsuicamOuterWilds : ModBehaviour
    {
        const int Width = 1920, Height = 1080;

        readonly float[] _pose = new float[8];
        bool _ready;
        System.IntPtr _renderEvent;
        RenderTexture _rt; // the tsuicam camera renders here; sent via Spout2
        Transform _stage;   // NomaiVR's tracking origin ("VrGameStage"): hands are placed in it with SteamVR poses
        Camera _cam;
        OWCamera _playerCam;

        // OWCamera settings that drive the far camera, skybox and viewmodels. Everything else
        // (its Camera, far camera, command buffers) the new OWCamera builds itself in Awake.
        static readonly string[] OwCameraSettings = { "_useFarCamera", "_farCameraDist", "_renderSkybox", "_useViewmodels", "_viewmodelFOV" };
        const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        void Start()
        {
            string dll = Path.Combine(ModHelper.Manifest.ModFolderPath, "TsuicamKit.dll");
            if (!TsuicamKit.Load(dll))
            {
                ModHelper.Console.WriteLine("tsuicam: cannot load " + dll);
                return;
            }
            int port = ModHelper.Config.GetSettingsValue<int>("port"); // must match the tsuicam app
            // Unity space: TsuicamKit mirrors Z like the SteamVR Unity plugin does
            if (TsuicamKit.tak_init("OuterWilds", port, TsuicamKit.SpaceUnity) != 1)
            {
                ModHelper.Console.WriteLine("tsuicam: cannot listen on UDP " + port);
                return;
            }
            _renderEvent = TsuicamKit.tak_render_event_func();
            // Unity's D3D11 render textures arrive upside down in Spout: let TsuicamKit flip them
            TsuicamKit.tak_set("flipVertical", 1f);
            _rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { name = "TsuicamCamera" };
            _rt.Create();
            TsuicamKit.tak_set_frame_d3d11(_rt.GetNativeTexturePtr());
            _ready = true;
            ModHelper.Console.WriteLine("tsuicam: ready, listening on 127.0.0.1:" + port);
            StartCoroutine(SendAtEndOfFrame());
        }

        void LateUpdate()
        {
            if (!_ready) return;
            bool fresh = TsuicamKit.tak_get_camera(_pose) == 1;
            if (fresh && _stage == null)
            {
                var go = GameObject.Find("VrGameStage");
                _stage = go != null ? go.transform : null;
            }
            if (!fresh || _stage == null)
            {
                if (_cam != null) _cam.enabled = false;
                return;
            }
            if (_cam == null) CreateCamera();

            _cam.transform.localPosition = new Vector3(_pose[0], _pose[1], _pose[2]);
            _cam.transform.localRotation = new Quaternion(_pose[3], _pose[4], _pose[5], _pose[6]);
            _cam.fieldOfView = _pose[7];
            // NomaiVR changes the player camera's mask when eyes close (wake-up, sleep) and in the pause menu:
            // follow it every frame instead of keeping the mask from the moment the camera was created.
            if (_playerCam != null) _cam.cullingMask = _playerCam.mainCamera.cullingMask;
            _cam.enabled = true;
        }

        void CreateCamera()
        {
            // Built inactive, so the OWCamera's Awake runs only after everything is copied in.
            var go = new GameObject("TsuicamCamera");
            go.SetActive(false);
            go.transform.SetParent(_stage, false);
            _cam = go.AddComponent<Camera>();

            // Copy from the player's camera (layers, clipping, clear flags ...).
            // Camera.main can be a NomaiVR helper camera that only draws tools.
            _playerCam = Locator.GetPlayerCamera();
            var main = _playerCam != null ? _playerCam.mainCamera : Camera.main;
            if (main != null)
            {
                _cam.CopyFrom(main); // also copies its transform and layer
                go.transform.SetParent(_stage, false);
                go.transform.localScale = Vector3.one;
                ModHelper.Console.WriteLine($"tsuicam: copied camera '{main.name}' (mask {main.cullingMask}, far {main.farClipPlane})");
            }
            _cam.stereoTargetEye = StereoTargetEyeMask.None; // mono, not to the headset
            _cam.targetTexture = _rt;
            _cam.depth = -10;
            go.AddComponent<FlareLayer>();

            // Outer Wilds draws far scenery with a second camera and the sky with a command buffer, both
            // managed by OWCamera. Give ours its own OWCamera with the player's settings so it builds them too.
            // OWCamera.Awake does not register with Locator, so this does not become the player camera.
            OWCamera ow = null;
            if (_playerCam != null)
            {
                ow = go.AddComponent<OWCamera>();
                var copied = new System.Collections.Generic.List<string>();
                foreach (var name in OwCameraSettings)
                {
                    var f = typeof(OWCamera).GetField(name, AnyInstance);
                    if (f == null) continue;
                    f.SetValue(ow, f.GetValue(_playerCam));
                    copied.Add(name + "=" + f.GetValue(ow));
                }
                ModHelper.Console.WriteLine("tsuicam: OWCamera " + string.Join(", ", copied.ToArray()));

                // Planetary fog: only the shader is needed, the effect makes its own material
                var playerFog = _playerCam.GetComponent<PlanetaryFogImageEffect>();
                if (playerFog != null)
                {
                    var fog = go.AddComponent<PlanetaryFogImageEffect>();
                    var shader = typeof(PlanetaryFogImageEffect).GetField("fogShader", AnyInstance);
                    shader?.SetValue(fog, shader.GetValue(playerFog));
                    ModHelper.Console.WriteLine("tsuicam: planetary fog added");
                }
            }

            go.SetActive(true); // OWCamera.Awake: far camera, skybox, grab pass

            // Awake remembers our clear flags for the far camera, but we copied them from the player's camera
            // after its own Awake had already changed them. Use the player's original ones.
            if (ow != null)
            {
                var orig = typeof(OWCamera).GetField("_mainCameraOriginalClearFlags", AnyInstance);
                orig?.SetValue(ow, orig.GetValue(_playerCam));
            }
            ModHelper.Console.WriteLine("tsuicam: camera added under VrGameStage");
        }

        IEnumerator SendAtEndOfFrame()
        {
            var wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                if (_cam != null && _cam.enabled)
                {
                    // Send from the render thread
                    GL.IssuePluginEvent(_renderEvent, 1);
                }
            }
        }

        void OnDestroy()
        {
            if (_cam != null) _cam.targetTexture = null;
            if (_ready) TsuicamKit.tak_set_frame_d3d11(System.IntPtr.Zero);
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
        }
    }
}

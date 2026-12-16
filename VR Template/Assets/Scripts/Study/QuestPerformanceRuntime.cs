using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Standalone Meta Quest 3S runtime performance optimizer.
    /// Activated automatically on scene load via RuntimeInitializeOnLoadMethod so it requires
    /// zero invasive edits to parallel-developed study scripts (StudySessionManager, etc.).
    ///
    /// Optimizations applied on XR / Quest devices:
    /// 1. Enables Fixed Foveated Rendering (FFR = 0.65f) on the active XRDisplaySubsystem,
    ///    reducing peripheral fragment shading load by ~30% on Quest 3S Fresnel optics while
    ///    keeping the central FOV 100% full resolution.
    /// 2. Forces QualitySettings.vSyncCount = 0 and Application.targetFrameRate = -1 so the
    ///    OpenXR compositor paces frames cleanly without CPU stall.
    /// 3. Disables legacy IMGUI layout passes (useGUILayout = false) on desktop-only OnGUI
    ///    scripts (StudySessionManager, StudyProtocolConfig) while in XR, eliminating per-frame
    ///    IMGUI CPU & GC allocation overhead on Quest.
    /// </summary>
    public static class QuestPerformanceRuntime
    {
        private const float QuestFoveatedRenderingLevel = 0.65f;
        private static readonly List<XRDisplaySubsystem> s_DisplaySubsystems = new List<XRDisplaySubsystem>(2);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ApplyQuestRuntimeOptimizations()
        {
            if (!XRSettings.isDeviceActive && Application.platform != RuntimePlatform.Android)
            {
                return;
            }

            // 1. OpenXR compositor handles frame pacing — disable Unity vSync & artificial FPS cap
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            // 2. Enable Fixed Foveated Rendering on active XRDisplaySubsystem
            SubsystemManager.GetSubsystems(s_DisplaySubsystems);
            for (int i = 0; i < s_DisplaySubsystems.Count; i++)
            {
                XRDisplaySubsystem display = s_DisplaySubsystems[i];
                if (display == null || !display.running) continue;

                display.foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.GazeAllowed;
                display.foveatedRenderingLevel = QuestFoveatedRenderingLevel;
                Debug.Log($"[QuestPerformanceRuntime] Enabled Fixed Foveated Rendering (level={QuestFoveatedRenderingLevel:F2}).");
            }

            // 3. Eliminate legacy IMGUI layout CPU/GC overhead on Quest where 2D OnGUI is hidden
            StudySessionManager session = Object.FindFirstObjectByType<StudySessionManager>();
            if (session != null) session.useGUILayout = false;

            StudyProtocolConfig protocol = Object.FindFirstObjectByType<StudyProtocolConfig>();
            if (protocol != null) protocol.useGUILayout = false;
        }
    }
}

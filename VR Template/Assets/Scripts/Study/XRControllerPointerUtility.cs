using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Shared OpenXR controller aim/pointer ray builder for Meta Quest 3S Touch Plus
    /// and Oculus Touch profiles, with grip-pose fallback.
    /// </summary>
    public static class XRControllerPointerUtility
    {
        private struct CachedPointerUsages
        {
            public bool Resolved;
            public InputFeatureUsage<Vector3> PosUsage;
            public InputFeatureUsage<Quaternion> RotUsage;
        }

        private static readonly List<InputFeatureUsage> s_UsageScratch = new List<InputFeatureUsage>(32);
        private static readonly Dictionary<string, CachedPointerUsages> s_UsageCache =
            new Dictionary<string, CachedPointerUsages>(4);

        /// <summary>
        /// Resolves OpenXR "pointer"/"aim" position and rotation feature usages once per device name.
        /// </summary>
        public static bool ResolvePointerUsages(
            InputDevice device,
            out InputFeatureUsage<Vector3> posUsage,
            out InputFeatureUsage<Quaternion> rotUsage)
        {
            posUsage = default;
            rotUsage = default;
            if (!device.isValid) return false;

            string key = string.IsNullOrEmpty(device.name) ? device.characteristics.ToString() : device.name;
            if (s_UsageCache.TryGetValue(key, out CachedPointerUsages cached))
            {
                posUsage = cached.PosUsage;
                rotUsage = cached.RotUsage;
                return cached.Resolved;
            }

            bool hasPos = false;
            bool hasRot = false;
            s_UsageScratch.Clear();
            if (device.TryGetFeatureUsages(s_UsageScratch))
            {
                for (int i = 0; i < s_UsageScratch.Count; i++)
                {
                    InputFeatureUsage u = s_UsageScratch[i];
                    string n = u.name.ToLowerInvariant();
                    if (!n.Contains("pointer") && !n.Contains("aim")) continue;

                    if (!hasPos && u.type == typeof(Vector3) && n.Contains("position"))
                    {
                        posUsage = u.As<Vector3>();
                        hasPos = true;
                    }
                    else if (!hasRot && u.type == typeof(Quaternion) && n.Contains("rotation"))
                    {
                        rotUsage = u.As<Quaternion>();
                        hasRot = true;
                    }
                }
            }

            bool resolved = hasPos && hasRot;
            s_UsageCache[key] = new CachedPointerUsages
            {
                Resolved = resolved,
                PosUsage = posUsage,
                RotUsage = rotUsage
            };
            Debug.Log($"[XRControllerPointerUtility] Aim source for '{key}': " +
                      (resolved ? $"pointer pose ({posUsage.name}/{rotUsage.name})" : "grip pose fallback"));
            return resolved;
        }

        /// <summary>
        /// Builds a world-space aiming ray from an XR controller node and its tracking-space grip anchor.
        /// </summary>
        public static bool TryBuildControllerRay(
            XRNode node,
            Transform gripAnchor,
            bool usePointerAimPose,
            float gripRayPitchOffsetDeg,
            out Ray ray,
            out InputDevice device)
        {
            device = InputDevices.GetDeviceAtXRNode(node);
            if (gripAnchor == null || (!device.isValid && XRSettings.isDeviceActive))
            {
                ray = default;
                return false;
            }

            Transform space = gripAnchor.parent;
            if (usePointerAimPose &&
                ResolvePointerUsages(device, out var posUsage, out var rotUsage) &&
                device.TryGetFeatureValue(posUsage, out Vector3 pPos) &&
                device.TryGetFeatureValue(rotUsage, out Quaternion pRot))
            {
                Vector3 worldPos = space != null ? space.TransformPoint(pPos) : pPos;
                Quaternion worldRot = space != null ? space.rotation * pRot : pRot;
                ray = new Ray(worldPos, worldRot * Vector3.forward);
                return true;
            }

            Vector3 dir = Quaternion.AngleAxis(gripRayPitchOffsetDeg, gripAnchor.right) * gripAnchor.forward;
            ray = new Ray(gripAnchor.position, dir.normalized);
            return true;
        }
    }
}

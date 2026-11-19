using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum ZoneType
    {
        FutureGazeTaskArc = 0,
        QuestionnairePanel = 1
    }

    /// <summary>
    /// Editor-only Scene View Gizmo visualizing reserved clear spatial zones for
    /// future gaze fixation targets and post-condition VR questionnaires.
    /// Produces zero runtime rendering overhead.
    /// </summary>
    public class StudyZoneGizmo : MonoBehaviour
    {
        public ZoneType zoneType = ZoneType.FutureGazeTaskArc;
        public float gazeArcRadius = 6.0f;
        public float horizontalHalfAngleDeg = 38f;
        public float minElevationDeg = -6f;
        public float maxElevationDeg = 16f;
        public Vector2 questionnaireSize = new Vector2(1.4f, 0.85f);

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (zoneType == ZoneType.FutureGazeTaskArc)
            {
                DrawGazeTaskArcGizmo();
            }
            else
            {
                DrawQuestionnaireGizmo();
            }
        }

        private void DrawGazeTaskArcGizmo()
        {
            Vector3 pivot = new Vector3(0f, transform.position.y, 0f);
            Gizmos.color = new Color(0.2f, 0.88f, 0.78f, 0.45f);

            const int segments = 24;
            DrawElevationArc(pivot, gazeArcRadius, minElevationDeg, segments);
            DrawElevationArc(pivot, gazeArcRadius, maxElevationDeg, segments);
            DrawElevationArc(pivot, gazeArcRadius, 0.5f * (minElevationDeg + maxElevationDeg), segments);

            // Candidate 3x3 angular fixation slots (visualized in Editor only)
            float[] yaws = { -24f, 0f, 24f };
            float[] pitches = { minElevationDeg + 2f, 0.5f * (minElevationDeg + maxElevationDeg), maxElevationDeg - 2f };
            Gizmos.color = new Color(0.25f, 0.95f, 0.82f, 0.65f);
            foreach (float pitch in pitches)
            {
                foreach (float yaw in yaws)
                {
                    Vector3 dir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
                    Gizmos.DrawWireSphere(pivot + dir * gazeArcRadius, 0.14f);
                }
            }
        }

        private void DrawElevationArc(Vector3 pivot, float radius, float pitchDeg, int segments)
        {
            Vector3 prev = Vector3.zero;
            for (int i = 0; i <= segments; i++)
            {
                float t = (float)i / segments;
                float yaw = Mathf.Lerp(-horizontalHalfAngleDeg, horizontalHalfAngleDeg, t);
                Vector3 dir = Quaternion.Euler(-pitchDeg, yaw, 0f) * Vector3.forward;
                Vector3 pt = pivot + dir * radius;
                if (i > 0) Gizmos.DrawLine(prev, pt);
                prev = pt;
            }
        }

        private void DrawQuestionnaireGizmo()
        {
            Matrix4x4 prevMatrix = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.95f, 0.78f, 0.28f, 0.65f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(questionnaireSize.x, questionnaireSize.y, 0.03f));
            Gizmos.matrix = prevMatrix;
        }
#endif
    }
}

using System;
using System.Text;

namespace VRHeartbeatStudy
{
    [Serializable]
    public struct StudyConditionSpec
    {
        public int Index;
        public string ConditionCode;
        public string DisplayLabel;
        public FeedbackModality Modality;
        public FeedbackSpeed Speed;

        public StudyConditionSpec(
            int index,
            string conditionCode,
            string displayLabel,
            FeedbackModality modality,
            FeedbackSpeed speed)
        {
            Index = index;
            ConditionCode = conditionCode;
            DisplayLabel = displayLabel;
            Modality = modality;
            Speed = speed;
        }
    }

    /// <summary>
    /// Carryover-balanced 8x8 Williams Latin Square for the 4 (Visual/Audio/Haptic/Combined)
    /// x 2 (Normal 0% / Faster +20%) within-subjects experimental design.
    /// Every condition appears once per position and precedes every other condition equally often.
    /// With 16 participants (P01..P16), each of the 8 rows is executed exactly twice.
    /// </summary>
    public static class WilliamsLatinSquare
    {
        public const int ConditionCount = 8;

        public static readonly StudyConditionSpec[] CanonicalConditions =
        {
            new StudyConditionSpec(0, "Vis_Real", "Visual — Normal (0%)",     FeedbackModality.Visual,   FeedbackSpeed.Real_Normal),
            new StudyConditionSpec(1, "Vis_Fast", "Visual — Faster (+20%)",   FeedbackModality.Visual,   FeedbackSpeed.Faster_Plus20),
            new StudyConditionSpec(2, "Aud_Real", "Audio — Normal (0%)",      FeedbackModality.Audio,    FeedbackSpeed.Real_Normal),
            new StudyConditionSpec(3, "Aud_Fast", "Audio — Faster (+20%)",    FeedbackModality.Audio,    FeedbackSpeed.Faster_Plus20),
            new StudyConditionSpec(4, "Hap_Real", "Haptic — Normal (0%)",     FeedbackModality.Haptic,   FeedbackSpeed.Real_Normal),
            new StudyConditionSpec(5, "Hap_Fast", "Haptic — Faster (+20%)",   FeedbackModality.Haptic,   FeedbackSpeed.Faster_Plus20),
            new StudyConditionSpec(6, "Cmb_Real", "Combined — Normal (0%)",   FeedbackModality.Combined, FeedbackSpeed.Real_Normal),
            new StudyConditionSpec(7, "Cmb_Fast", "Combined — Faster (+20%)", FeedbackModality.Combined, FeedbackSpeed.Faster_Plus20)
        };

        // Standard even-order (n=8) Williams Latin Square:
        // Row 0 = { 0, 1, 7, 2, 6, 3, 5, 4 }; Row r = (Row 0 + r) mod 8.
        private static readonly int[,] Matrix =
        {
            { 0, 1, 7, 2, 6, 3, 5, 4 },
            { 1, 2, 0, 3, 7, 4, 6, 5 },
            { 2, 3, 1, 4, 0, 5, 7, 6 },
            { 3, 4, 2, 5, 1, 6, 0, 7 },
            { 4, 5, 3, 6, 2, 7, 1, 0 },
            { 5, 6, 4, 7, 3, 0, 2, 1 },
            { 6, 7, 5, 0, 4, 1, 3, 2 },
            { 7, 0, 6, 1, 5, 2, 4, 3 }
        };

        public static int GetRowIndexForParticipant(string participantId)
        {
            if (!string.IsNullOrWhiteSpace(participantId))
            {
                // Extract numeric digits from IDs like "P01", "P07", "VP12", "P99_TEST"
                StringBuilder digits = new StringBuilder();
                foreach (char ch in participantId)
                {
                    if (char.IsDigit(ch))
                        digits.Append(ch);
                }

                if (digits.Length > 0 && int.TryParse(digits.ToString(), out int numericId) && numericId > 0)
                {
                    return (numericId - 1) % ConditionCount;
                }

                uint hash = 2166136261u;
                foreach (char ch in participantId)
                {
                    hash = (hash ^ ch) * 16777619u;
                }
                return (int)(hash % ConditionCount);
            }
            return 0;
        }

        public static StudyConditionSpec[] GetSequenceForRow(int rowIndex)
        {
            int row = ((rowIndex % ConditionCount) + ConditionCount) % ConditionCount;
            StudyConditionSpec[] sequence = new StudyConditionSpec[ConditionCount];
            for (int col = 0; col < ConditionCount; col++)
            {
                sequence[col] = CanonicalConditions[Matrix[row, col]];
            }
            return sequence;
        }

        /// <summary>
        /// Returns a 2-block Audio-only sequence (Aud_Real & Aud_Fast), counterbalanced by row parity.
        /// </summary>
        public static StudyConditionSpec[] GetAudioOnlySequence(int rowIndex)
        {
            bool normalFirst = (((rowIndex % 2) + 2) % 2) == 0;
            return normalFirst
                ? new[] { CanonicalConditions[2], CanonicalConditions[3] }
                : new[] { CanonicalConditions[3], CanonicalConditions[2] };
        }

        /// <summary>
        /// Returns a 2-block Visual-only sequence (Vis_Real & Vis_Fast), counterbalanced by row parity.
        /// </summary>
        public static StudyConditionSpec[] GetVisualOnlySequence(int rowIndex)
        {
            bool normalFirst = (((rowIndex % 2) + 2) % 2) == 0;
            return normalFirst
                ? new[] { CanonicalConditions[0], CanonicalConditions[1] }
                : new[] { CanonicalConditions[1], CanonicalConditions[0] };
        }

        /// <summary>
        /// Returns a 2-block Haptic-only sequence (Hap_Real & Hap_Fast), counterbalanced by row parity.
        /// </summary>
        public static StudyConditionSpec[] GetHapticOnlySequence(int rowIndex)
        {
            bool normalFirst = (((rowIndex % 2) + 2) % 2) == 0;
            return normalFirst
                ? new[] { CanonicalConditions[4], CanonicalConditions[5] }
                : new[] { CanonicalConditions[5], CanonicalConditions[4] };
        }

        /// <summary>
        /// Returns a 2-block Combined-only sequence (Cmb_Real & Cmb_Fast), counterbalanced by row parity.
        /// </summary>
        public static StudyConditionSpec[] GetCombinedOnlySequence(int rowIndex)
        {
            bool normalFirst = (((rowIndex % 2) + 2) % 2) == 0;
            return normalFirst
                ? new[] { CanonicalConditions[6], CanonicalConditions[7] }
                : new[] { CanonicalConditions[7], CanonicalConditions[6] };
        }

        public static string FormatSequenceSummary(int rowIndex)
        {
            return FormatSequenceSummary(GetSequenceForRow(rowIndex));
        }

        public static string FormatSequenceSummary(StudyConditionSpec[] sequence)
        {
            if (sequence == null || sequence.Length == 0)
            {
                return string.Empty;
            }
            string[] codes = new string[sequence.Length];
            for (int i = 0; i < sequence.Length; i++)
            {
                codes[i] = sequence[i].ConditionCode;
            }
            return string.Join(" -> ", codes);
        }
    }
}

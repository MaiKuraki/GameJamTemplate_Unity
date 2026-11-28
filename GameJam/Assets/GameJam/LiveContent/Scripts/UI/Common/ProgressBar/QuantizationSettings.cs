using System;

namespace GameJam.UI
{
    [Serializable]
    public struct QuantizationSettings
    {
        public bool Enabled;
        public int Steps;
        public bool SnapToStep;
        public bool AnimatePerStep;

        public static QuantizationSettings Default => new()
        {
            Enabled = false,
            Steps = 10,
            SnapToStep = true,
            AnimatePerStep = false
        };

        public float Quantize(float value)
        {
            if (!Enabled || Steps <= 0) return value;
            return SnapToStep
                ? (float)Math.Floor(value * Steps) / Steps
                : value;
        }

        public int GetDiscreteValue(float normalizedValue)
        {
            if (Steps <= 0) return 0;
            return (int)Math.Floor(normalizedValue * Steps);
        }
    }
}

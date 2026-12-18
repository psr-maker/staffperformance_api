namespace StaffWork_Track.Services
{
    /// <summary>
    /// Percent performance type: Incline (reach target or above) or
    /// Decline (stay at target or below).
    /// </summary>
    public static class PercentPerformance
    {
        public const string Type = "Percent";
        public const string Incline = "Incline";
        public const string Decline = "Decline";

        public static bool IsPercent(string? performanceType) =>
            string.Equals(
                performanceType?.Trim(),
                Type,
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Returns Incline / Decline or null when invalid.</summary>
        public static string? NormalizeDirection(string? direction)
        {
            var value = direction?.Trim();
            if (string.Equals(value, Incline, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Increase", StringComparison.OrdinalIgnoreCase))
                return Incline;
            if (string.Equals(value, Decline, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Decrease", StringComparison.OrdinalIgnoreCase))
                return Decline;
            return null;
        }

        /// <summary>
        /// Positive when the target is met, Negative when missed.
        /// Null when there is nothing to judge yet.
        /// </summary>
        public static string? Result(
            string? direction,
            decimal? target,
            decimal? achieved)
        {
            if (!target.HasValue || !achieved.HasValue) return null;
            var dir = NormalizeDirection(direction);
            if (dir == null) return null;

            bool positive = dir == Decline
                ? achieved.Value <= target.Value
                : achieved.Value >= target.Value;

            return positive ? "positive" : "negative";
        }

        /// <summary>
        /// Percentage points from the normal score. Always uses the ratio,
        /// including when the target is met or beaten. Kept within 0-100.
        /// Incline: normalScore * achieved / target
        /// Decline: normalScore * target / achieved
        /// </summary>
        public static int ApplyScore(
            int normalScore,
            string? direction,
            decimal? target,
            decimal? achieved)
        {
            if (!target.HasValue || !achieved.HasValue) return 0;
            var dir = NormalizeDirection(direction);
            if (dir == null) return 0;

            bool decrease = dir == Decline;

            // Decrease with a 0% target: every 1% over the target takes
            // 1 point off 100 (floor 0). Example: achieved 2 => 98%.
            if (decrease && target.Value <= 0)
            {
                decimal gradual = Math.Max(0m, 100m - achieved.Value) / 100m;
                var gradualScore = (int)Math.Round(
                    normalScore * gradual,
                    MidpointRounding.AwayFromZero);
                return Math.Clamp(gradualScore, 0, 100);
            }

            if (target.Value <= 0)
                return achieved.Value <= 0 ? normalScore : 100;

            // Achieved 0 on a decrease target cannot be divided. It is the
            // best result, so the score is the maximum.
            if (decrease && achieved.Value <= 0)
                return 100;

            decimal ratio = decrease
                ? target.Value / achieved.Value
                : achieved.Value / target.Value;

            var scored = (int)Math.Round(
                normalScore * ratio,
                MidpointRounding.AwayFromZero);

            return Math.Clamp(scored, 0, 100);
        }
    }
}

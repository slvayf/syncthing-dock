using System;

namespace SyncthingDock.Services
{
    public enum SyncthingSupportState
    {
        Unknown,
        Supported,
        Unsupported
    }

    /// <summary>
    /// Single source of truth for the Syncthing support floor.
    /// Change MinimumSupportedVersion when the support policy moves, then update the
    /// README supported-version section. Runtime checks and user-facing messages all
    /// derive from this value.
    /// </summary>
    public static class SyncthingSupport
    {
        public static readonly Version MinimumSupportedVersion = new Version(2, 2, 0);

        public static string MinimumSupportedVersionText
        {
            get { return "v" + MinimumSupportedVersion.ToString(3); }
        }

        public static string RequirementText
        {
            get { return "需要 Syncthing " + MinimumSupportedVersionText + " 或更高版本"; }
        }

        /// <summary>
        /// Evaluates a Syncthing /rest/system/version string. The numeric core is
        /// compared by SemVer precedence: a prerelease of the minimum version
        /// (for example v2.2.0-rc.1) is below the supported stable floor, while
        /// build metadata after '+' is ignored.
        /// </summary>
        public static SyncthingSupportState Evaluate(string rawVersion)
        {
            Version version;
            bool preRelease;
            if (!TryParseVersion(rawVersion, out version, out preRelease))
                return SyncthingSupportState.Unknown;

            int cmp = version.CompareTo(MinimumSupportedVersion);
            if (cmp > 0) return SyncthingSupportState.Supported;
            if (cmp == 0) return preRelease ? SyncthingSupportState.Unsupported : SyncthingSupportState.Supported;
            return SyncthingSupportState.Unsupported;
        }

        private static bool TryParseVersion(string rawVersion, out Version version, out bool preRelease)
        {
            version = null;
            preRelease = false;
            if (string.IsNullOrWhiteSpace(rawVersion)) return false;

            string s = rawVersion.Trim();
            if (s.Length > 1 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);

            int plus = s.IndexOf('+');
            string withoutBuild = plus >= 0 ? s.Substring(0, plus) : s;
            int dash = withoutBuild.IndexOf('-');
            preRelease = dash >= 0;
            string core = dash >= 0 ? withoutBuild.Substring(0, dash) : withoutBuild;

            Version parsed;
            if (!Version.TryParse(core, out parsed)) return false;
            if (parsed.Major < 0 || parsed.Minor < 0 || parsed.Build < 0) return false;
            version = new Version(parsed.Major, parsed.Minor, parsed.Build);
            return true;
        }
    }
}

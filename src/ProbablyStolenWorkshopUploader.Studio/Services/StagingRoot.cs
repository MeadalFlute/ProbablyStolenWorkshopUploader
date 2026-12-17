using System;
using System.Collections.Generic;
using System.IO;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Scanning copies every file into a staging folder, so an unwritable staging root fails the
    /// whole scan with "没有读写权限" — which reads to users as a broken tool rather than a bad
    /// folder. The configured path can go bad in ways nobody expects: a Low-integrity folder, a
    /// cloud-sync placeholder, a disconnected drive letter, antivirus quarantine. Pick the first
    /// candidate that actually accepts a file, and say so in the log.
    /// </summary>
    internal static class StagingRoot
    {
        private static string resolved;
        private static string reason = "";

        /// <summary>The staging root in use, after probing. Empty until <see cref="Resolve"/> runs.</summary>
        internal static string Current => resolved ?? "";

        /// <summary>Why the configured path was rejected; empty when it worked.</summary>
        internal static string FallbackReason => reason;

        internal static string Resolve(StudioSettings settings)
        {
            if (resolved != null) return resolved;
            var configured = settings?.EffectiveStagingRoot ?? "";
            foreach (var candidate in Candidates(configured))
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                if (Probe(candidate, out var error))
                {
                    resolved = candidate;
                    if (!string.Equals(candidate, configured, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "配置的暂存目录不可用（" + reason + "），改用：" + candidate;
                        StudioLog.Warn(reason);
                    }
                    return resolved;
                }
                if (string.IsNullOrEmpty(reason)) reason = candidate + "：" + error;
            }
            // Nothing worked; hand back the configured path so the caller fails with the real reason.
            resolved = configured;
            StudioLog.Error("找不到可写的暂存目录：" + reason);
            return resolved;
        }

        /// <summary>Configured path first, then %TEMP%, then the program folder.</summary>
        private static IEnumerable<string> Candidates(string configured)
        {
            yield return configured;
            yield return Path.Combine(Path.GetTempPath(), "PSWorkshopStaging");
            yield return Path.Combine(AppContext.BaseDirectory, "staging");
        }

        internal static bool Probe(string path, out string error)
        {
            error = "";
            try
            {
                Directory.CreateDirectory(path);
                var probe = Path.Combine(path, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + "：" + e.Message;
                return false;
            }
        }

        internal static bool Probe(string path) => Probe(path, out _);

        /// <summary>Forgets the cached choice, e.g. after the user changes the staging folder.</summary>
        internal static void Reset()
        {
            resolved = null;
            reason = "";
        }
    }
}

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SleepEnforcer
{
    public interface IUpdateApplier
    {
        string UpdatesDirectory { get; }
        bool VerifyFile(string filePath, long expectedSize, string expectedSha256, out UpdateErrorKind errorKind, out string errorMessage);
        bool StartApplyUpdate(UpdateApplyOptions options, out string errorMessage);
    }

    internal sealed class FileSystemReplacer : IFileReplacer
    {
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite)
        {
            File.Copy(sourcePath, destinationPath, overwrite);
        }

        public void MoveFile(string sourcePath, string destinationPath)
        {
            File.Move(sourcePath, destinationPath);
        }

        public void DeleteFile(string path)
        {
            File.Delete(path);
        }

        public bool FileExists(string path)
        {
            return File.Exists(path);
        }
    }

    public sealed class WindowsUpdateApplier : IUpdateApplier
    {
        private readonly string _updatesDirectory;

        public WindowsUpdateApplier()
            : this(UpdateApplier.GetDefaultUpdatesDirectory())
        {
        }

        public WindowsUpdateApplier(string updatesDirectory)
        {
            _updatesDirectory = updatesDirectory ?? UpdateApplier.GetDefaultUpdatesDirectory();
        }

        public string UpdatesDirectory
        {
            get { return _updatesDirectory; }
        }

        public bool VerifyFile(string filePath, long expectedSize, string expectedSha256, out UpdateErrorKind errorKind, out string errorMessage)
        {
            return UpdateApplier.VerifyFileIntegrity(filePath, expectedSize, expectedSha256, out errorKind, out errorMessage);
        }

        public bool StartApplyUpdate(UpdateApplyOptions options, out string errorMessage)
        {
            errorMessage = "";
            try
            {
                Process proc = UpdateApplier.StartApplyUpdateProcess(options);
                if (proc == null)
                {
                    errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed);
                    return false;
                }
                proc.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }

    public static class UpdateApplier
    {
        public const string ApplyUpdateArg = "--apply-update";
        public const string TargetArg = "--target";
        public const string SourceArg = "--source";
        public const string WaitPidArg = "--wait-pid";
        public const string ExpectedSha256Arg = "--expected-sha256";
        public const string ExpectedSizeArg = "--expected-size";
        public const string UpdatedFromArg = "--updated-from";

        public static string GetDefaultUpdatesDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(localAppData, "SleepEnforcer"), "updates");
        }

        public static string SanitizeUpdatesFileName(SemanticVersion version)
        {
            string ver = version != null ? version.ToString() : "0.0.0";
            return "SleepEnforcer-v" + ver + ".exe";
        }

        public static bool IsApplyUpdateInvocation(string[] args)
        {
            if (args == null)
            {
                return false;
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], ApplyUpdateArg, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool TryParseUpdatedFromArg(string[] args, out string previousVersion)
        {
            previousVersion = "";
            if (args == null)
            {
                return false;
            }

            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], UpdatedFromArg, StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = args[i + 1];
                    SemanticVersion parsed;
                    if (SemanticVersion.TryParse(candidate, out parsed))
                    {
                        previousVersion = parsed.ToString();
                        return true;
                    }
                    return false;
                }
            }

            return false;
        }

        public static string BuildApplyUpdateArguments(UpdateApplyOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException("options");
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(ApplyUpdateArg);
            sb.Append(' ').Append(TargetArg).Append(' ').Append(QuoteArg(options.TargetPath));
            sb.Append(' ').Append(SourceArg).Append(' ').Append(QuoteArg(options.SourcePath));
            sb.Append(' ').Append(WaitPidArg).Append(' ').Append(options.WaitPid.ToString(CultureInfo.InvariantCulture));
            sb.Append(' ').Append(ExpectedSha256Arg).Append(' ').Append(QuoteArg((options.ExpectedSha256 ?? "").Trim().ToLowerInvariant()));
            sb.Append(' ').Append(ExpectedSizeArg).Append(' ').Append(options.ExpectedSize.ToString(CultureInfo.InvariantCulture));

            if (!string.IsNullOrWhiteSpace(options.UpdatedFromVersion))
            {
                sb.Append(' ').Append(UpdatedFromArg).Append(' ').Append(QuoteArg(options.UpdatedFromVersion.Trim()));
            }

            return sb.ToString();
        }

        public static bool TryParseApplyUpdateArgs(string[] args, out UpdateApplyOptions options, out string error)
        {
            options = null;
            error = "";

            if (!IsApplyUpdateInvocation(args))
            {
                error = "Missing --apply-update flag.";
                return false;
            }

            UpdateApplyOptions parsed = new UpdateApplyOptions();
            parsed.AllowedSourceDirectory = GetDefaultUpdatesDirectory();
            parsed.RelaunchAfterApply = true;

            for (int i = 0; i < args.Length; i++)
            {
                string token = args[i];
                if (string.Equals(token, ApplyUpdateArg, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(token, TargetArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --target."; return false; }
                    parsed.TargetPath = args[++i];
                }
                else if (string.Equals(token, SourceArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --source."; return false; }
                    parsed.SourcePath = args[++i];
                }
                else if (string.Equals(token, WaitPidArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --wait-pid."; return false; }
                    int pid;
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0)
                    {
                        error = "Invalid --wait-pid value.";
                        return false;
                    }
                    parsed.WaitPid = pid;
                }
                else if (string.Equals(token, ExpectedSha256Arg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --expected-sha256."; return false; }
                    parsed.ExpectedSha256 = args[++i].Trim().ToLowerInvariant();
                }
                else if (string.Equals(token, ExpectedSizeArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --expected-size."; return false; }
                    long size;
                    if (!long.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out size) || size <= 0)
                    {
                        error = "Invalid --expected-size value.";
                        return false;
                    }
                    parsed.ExpectedSize = size;
                }
                else if (string.Equals(token, UpdatedFromArg, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) { error = "Missing value for --updated-from."; return false; }
                    parsed.UpdatedFromVersion = args[++i].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(parsed.TargetPath))
            {
                error = "Missing required --target path.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(parsed.SourcePath))
            {
                error = "Missing required --source path.";
                return false;
            }
            if (parsed.WaitPid <= 0)
            {
                error = "Missing required --wait-pid.";
                return false;
            }
            if (parsed.ExpectedSize <= 0)
            {
                error = "Missing required --expected-size.";
                return false;
            }
            if (!UpdatePolicy.IsValidSha256Hex(parsed.ExpectedSha256))
            {
                error = "Invalid --expected-sha256.";
                return false;
            }

            options = parsed;
            return true;
        }

        public static string QuoteArg(string arg)
        {
            if (arg == null || arg.Length == 0)
            {
                return "\"\"";
            }

            bool needsQuotes = false;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\v' || c == '"')
                {
                    needsQuotes = true;
                    break;
                }
            }

            if (!needsQuotes)
            {
                return arg;
            }

            StringBuilder sb = new StringBuilder(arg.Length + 8);
            sb.Append('"');

            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }

            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }

            sb.Append('"');
            return sb.ToString();
        }

        public static bool IsPathWithinDirectory(string candidatePath, string allowedDirectory)
        {
            if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(allowedDirectory))
            {
                return false;
            }

            try
            {
                string fullCandidate = Path.GetFullPath(candidatePath);
                string fullAllowed = Path.GetFullPath(allowedDirectory);
                string sep = Path.DirectorySeparatorChar.ToString();

                string allowedTrimmed = fullAllowed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string allowedWithSep = allowedTrimmed + sep;

                if (string.Equals(
                    fullCandidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    allowedTrimmed,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return fullCandidate.StartsWith(allowedWithSep, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string ComputeFileSha256(string filePath)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public static bool VerifyFileIntegrity(
            string filePath,
            long expectedSize,
            string expectedSha256,
            out UpdateErrorKind errorKind,
            out string errorMessage)
        {
            errorKind = UpdateErrorKind.None;
            errorMessage = "";

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                errorKind = UpdateErrorKind.ApplyFailed;
                errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed);
                return false;
            }

            if (!UpdatePolicy.IsValidSha256Hex(expectedSha256))
            {
                errorKind = UpdateErrorKind.MissingChecksum;
                errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.MissingChecksum);
                return false;
            }

            try
            {
                FileInfo info = new FileInfo(filePath);
                if (expectedSize <= 0 || info.Length != expectedSize)
                {
                    errorKind = UpdateErrorKind.SizeMismatch;
                    errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.SizeMismatch);
                    return false;
                }

                string actualSha = ComputeFileSha256(filePath);
                if (!UpdatePolicy.FixedTimeEqualsHex(actualSha, expectedSha256))
                {
                    errorKind = UpdateErrorKind.ChecksumMismatch;
                    errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ChecksumMismatch);
                    return false;
                }

                return true;
            }
            catch (IOException)
            {
                errorKind = UpdateErrorKind.DiskError;
                errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                errorKind = UpdateErrorKind.PermissionDenied;
                errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.PermissionDenied);
                return false;
            }
        }

        public static Process StartApplyUpdateProcess(UpdateApplyOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException("options");
            }

            string allowedDir = string.IsNullOrWhiteSpace(options.AllowedSourceDirectory)
                ? GetDefaultUpdatesDirectory()
                : options.AllowedSourceDirectory;

            if (!IsPathWithinDirectory(options.SourcePath, allowedDir))
            {
                throw new InvalidOperationException("Source executable is outside the allowed updates directory.");
            }

            if (!string.Equals(Path.GetExtension(options.SourcePath), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Source update file must be an .exe executable.");
            }

            string fullSource = Path.GetFullPath(options.SourcePath);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fullSource;
            psi.Arguments = BuildApplyUpdateArguments(options);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Path.GetDirectoryName(fullSource);

            return Process.Start(psi);
        }

        public static UpdateApplyResult ExecuteApply(UpdateApplyOptions options)
        {
            if (options == null)
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed), false, "", false);
            }

            if (string.IsNullOrWhiteSpace(options.TargetPath) ||
                string.IsNullOrWhiteSpace(options.SourcePath) ||
                string.IsNullOrWhiteSpace(options.AllowedSourceDirectory))
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed), false, "", false);
            }

            string fullTarget;
            string fullSource;
            try
            {
                fullTarget = Path.GetFullPath(options.TargetPath);
                fullSource = Path.GetFullPath(options.SourcePath);
            }
            catch
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed), false, "", false);
            }

            if (!IsPathWithinDirectory(fullSource, options.AllowedSourceDirectory))
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, "更新來源路徑不安全，已取消覆蓋。", false, "", false);
            }

            if (!string.Equals(Path.GetExtension(fullSource), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, "更新來源檔案格式錯誤，已取消覆蓋。", false, "", false);
            }

            if (string.Equals(fullSource, fullTarget, StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, "更新來源與目標路徑不可相同，已取消覆蓋。", false, "", false);
            }

            UpdateErrorKind integrityError;
            string integrityMessage;
            if (!VerifyFileIntegrity(fullSource, options.ExpectedSize, options.ExpectedSha256, out integrityError, out integrityMessage))
            {
                return new UpdateApplyResult(false, integrityError, integrityMessage, false, "", false);
            }

            if (options.WaitPid > 0)
            {
                Func<int, int, int, bool> waiter = options.ProcessWaiter ?? WaitForProcessExit;
                int timeoutMs = options.WaitTimeoutMs > 0 ? options.WaitTimeoutMs : 15000;
                int pollMs = options.WaitPollIntervalMs > 0 ? options.WaitPollIntervalMs : 100;
                if (!waiter(options.WaitPid, timeoutMs, pollMs))
                {
                    return new UpdateApplyResult(false, UpdateErrorKind.ApplyFailed, "等待舊版程式結束逾時，已保留原本版本。", false, "", false);
                }
            }

            IFileReplacer replacer = options.FileReplacer ?? new FileSystemReplacer();
            Func<string, string, bool> starter = options.ProcessStarter ?? DefaultProcessStarter;
            string stagingPath = fullTarget + ".new";
            string backupPath = fullTarget + ".bak";

            try
            {
                if (replacer.FileExists(stagingPath))
                {
                    replacer.DeleteFile(stagingPath);
                }

                replacer.CopyFile(fullSource, stagingPath, true);
            }
            catch (UnauthorizedAccessException)
            {
                SafeDeleteWithReplacer(replacer, stagingPath);
                bool relaunchedOrig = TryRelaunchOriginal(options, starter, fullTarget);
                return new UpdateApplyResult(
                    false,
                    UpdateErrorKind.PermissionDenied,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.PermissionDenied),
                    false,
                    backupPath,
                    relaunchedOrig);
            }
            catch (Exception)
            {
                SafeDeleteWithReplacer(replacer, stagingPath);
                bool relaunchedOrig = TryRelaunchOriginal(options, starter, fullTarget);
                return new UpdateApplyResult(
                    false,
                    UpdateErrorKind.DiskError,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError),
                    false,
                    backupPath,
                    relaunchedOrig);
            }

            if (options.FileReplacer == null)
            {
                UpdateErrorKind stagedErr;
                string stagedMsg;
                if (!VerifyFileIntegrity(stagingPath, options.ExpectedSize, options.ExpectedSha256, out stagedErr, out stagedMsg))
                {
                    SafeDeleteWithReplacer(replacer, stagingPath);
                    bool relaunchedOrig = TryRelaunchOriginal(options, starter, fullTarget);
                    return new UpdateApplyResult(false, stagedErr, stagedMsg, false, backupPath, relaunchedOrig);
                }
            }

            int maxAttempts = options.ReplaceMaxAttempts > 0 ? options.ReplaceMaxAttempts : 10;
            int retryDelayMs = options.ReplaceRetryDelayMs >= 0 ? options.ReplaceRetryDelayMs : 300;
            bool succeeded = false;
            bool rolledBack = false;
            UpdateErrorKind finalError = UpdateErrorKind.ApplyFailed;

            try
            {
                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    bool movedOriginal = false;
                    try
                    {
                        if (replacer.FileExists(backupPath))
                        {
                            replacer.DeleteFile(backupPath);
                        }

                        if (replacer.FileExists(fullTarget))
                        {
                            replacer.MoveFile(fullTarget, backupPath);
                            movedOriginal = true;
                        }

                        replacer.MoveFile(stagingPath, fullTarget);
                        succeeded = true;
                        break;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        finalError = UpdateErrorKind.PermissionDenied;
                        if (movedOriginal && TryRollback(replacer, backupPath, fullTarget))
                        {
                            rolledBack = true;
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        finalError = UpdateErrorKind.ApplyFailed;
                        if (movedOriginal && TryRollback(replacer, backupPath, fullTarget))
                        {
                            rolledBack = true;
                        }

                        if (attempt < maxAttempts && retryDelayMs > 0)
                        {
                            Thread.Sleep(retryDelayMs);
                        }
                    }
                    catch (Exception)
                    {
                        finalError = UpdateErrorKind.ApplyFailed;
                        if (movedOriginal && TryRollback(replacer, backupPath, fullTarget))
                        {
                            rolledBack = true;
                        }
                        break;
                    }
                }
            }
            finally
            {
                if (!succeeded)
                {
                    if (TryRollback(replacer, backupPath, fullTarget))
                    {
                        rolledBack = true;
                    }
                    SafeDeleteWithReplacer(replacer, stagingPath);
                }
            }

            if (!succeeded)
            {
                bool relaunchedOrig = TryRelaunchOriginal(options, starter, fullTarget);
                return new UpdateApplyResult(
                    false,
                    finalError,
                    UpdatePolicy.GetFriendlyErrorMessage(finalError),
                    rolledBack,
                    backupPath,
                    relaunchedOrig);
            }

            bool relaunchedNew = false;
            if (options.RelaunchAfterApply)
            {
                string relaunchArgs = "";
                if (!string.IsNullOrWhiteSpace(options.UpdatedFromVersion))
                {
                    relaunchArgs = UpdatedFromArg + " " + QuoteArg(options.UpdatedFromVersion.Trim());
                }
                relaunchedNew = starter(fullTarget, relaunchArgs);
            }

            return new UpdateApplyResult(
                true,
                UpdateErrorKind.None,
                "已成功覆蓋為新版本。",
                false,
                backupPath,
                relaunchedNew);
        }

        private static bool TryRollback(IFileReplacer replacer, string backupPath, string targetPath)
        {
            try
            {
                if (replacer.FileExists(backupPath) && !replacer.FileExists(targetPath))
                {
                    replacer.MoveFile(backupPath, targetPath);
                    return true;
                }
            }
            catch
            {
                // Best-effort rollback.
            }
            return false;
        }

        private static void SafeDeleteWithReplacer(IFileReplacer replacer, string path)
        {
            try
            {
                if (replacer.FileExists(path))
                {
                    replacer.DeleteFile(path);
                }
            }
            catch
            {
                // Ignore staging cleanup error.
            }
        }

        private static bool TryRelaunchOriginal(
            UpdateApplyOptions options,
            Func<string, string, bool> starter,
            string fullTarget)
        {
            if (!options.RelaunchAfterApply || !File.Exists(fullTarget))
            {
                return false;
            }
            return starter(fullTarget, "");
        }

        private static bool DefaultProcessStarter(string exePath, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = arguments ?? "";
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exePath);
                Process proc = Process.Start(psi);
                if (proc != null)
                {
                    proc.Dispose();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool WaitForProcessExit(int pid, int timeoutMs, int pollIntervalMs)
        {
            if (pid <= 0)
            {
                return true;
            }

            int interval = pollIntervalMs > 0 ? pollIntervalMs : 100;
            Stopwatch sw = Stopwatch.StartNew();

            while (true)
            {
                try
                {
                    using (Process proc = Process.GetProcessById(pid))
                    {
                        if (proc.HasExited)
                        {
                            return true;
                        }
                    }
                }
                catch (ArgumentException)
                {
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }

                if (sw.ElapsedMilliseconds >= timeoutMs)
                {
                    return false;
                }

                Thread.Sleep(interval);
            }
        }

        public static int CleanupResidualFiles(string targetExePath, string updatesDirectory)
        {
            int removedCount = 0;
            string currentExePath = "";
            try
            {
                using (Process current = Process.GetCurrentProcess())
                {
                    if (current.MainModule != null && !string.IsNullOrEmpty(current.MainModule.FileName))
                    {
                        currentExePath = Path.GetFullPath(current.MainModule.FileName);
                    }
                }
            }
            catch
            {
                currentExePath = "";
            }

            if (!string.IsNullOrWhiteSpace(targetExePath))
            {
                if (TryDeleteResidualFile(targetExePath + ".bak", currentExePath)) removedCount++;
                if (TryDeleteResidualFile(targetExePath + ".new", currentExePath)) removedCount++;
            }

            if (!string.IsNullOrWhiteSpace(updatesDirectory) && Directory.Exists(updatesDirectory))
            {
                try
                {
                    string[] files = Directory.GetFiles(updatesDirectory);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string file = files[i];
                        string ext = Path.GetExtension(file);
                        if (string.Equals(ext, ".part", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            if (TryDeleteResidualFile(file, currentExePath)) removedCount++;
                        }
                    }
                }
                catch
                {
                    // Ignore directory enumeration failures.
                }
            }

            return removedCount;
        }

        private static bool TryDeleteResidualFile(string filePath, string currentExePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    return false;
                }

                string fullPath = Path.GetFullPath(filePath);
                if (!string.IsNullOrEmpty(currentExePath) &&
                    string.Equals(fullPath, currentExePath, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                File.Delete(fullPath);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SleepEnforcer
{
    public static class SyncConstants
    {
        public const byte ProtocolVersion = 0x01;
        public const int DefaultTcpPort = 47821;
        public const int DiscoveryUdpPort = 47822;
        public const int PairingTtlMinutes = 5;
        public const int MaxPairingFailures = 5;
        public const long ReplayWindowMs = 300000L;
        public const long ReplayCacheTtlMs = 600000L;
        public const int ReplayCacheMaxEntries = 2048;
        public const long MaxLockAlignMs = 28800000L;
        public const int Sei1HeaderBytes = 10;
        public const int MaxSei1PayloadBytes = 4096;
        public const int Ses1HeaderBytes = 52;
        public const int Ses1TagBytes = 32;
        public const int MinSes1CiphertextBytes = 16;
        public const int MaxSes1CiphertextBytes = 65536;
        public const int UdpPacketBytes = 28;
        public const int SocketTimeoutMs = 5000;
        public const int PersistentIdleTimeoutMs = 45000;
        public const int PeerLivenessTimeoutMs = 45000;
        public const int BeaconIntervalMs = 3000;
        public const int ReconnectPollIntervalMs = 10000;
        public const int MaxConcurrentConnections = 8;
        public const int MaxJsonDepth = 16;
        public const int MaxJsonStringLength = 65536;
        public const int RemoteResetDisplaySeconds = 60;
        public const string TimeSkewErrorMessage = "兩端裝置時間差異過大（超過 5 分鐘），請開啟自動對時";
        public const string FirewallHintMessage = "找不到裝置？請確認同 Wi-Fi 並允許 Windows 防火牆私人網路存取（或手動輸入電腦區網 IP 與配對碼）";
    }

    public enum SyncMsgType : byte
    {
        PairRequest = 0x01,
        PairResponse = 0x02,
        StateExchange = 0x03,
        SyncDelta = 0x04,
        SyncAck = 0x05,
        ActivityReset = 0x06,
        LockAlign = 0x07,
        Unpair = 0x08,
        Ping = 0x09,
        Pong = 0x0A,
        Error = 0x0F
    }

    public enum SyncSeiType : byte
    {
        PairInitReq = 0x00,
        PairInitResp = 0x01
    }

    public enum SyncConnectionState
    {
        Unpaired = 0,
        Pairing = 1,
        Searching = 2,
        Connected = 3,
        Offline = 4,
        Error = 5
    }

    public static class ActivityResetReason
    {
        public const string Steps = "steps";
        public const string Location = "location";
        public const string PcIdle = "pc_idle";

        public static bool IsValid(string reason)
        {
            return string.Equals(reason, Steps, StringComparison.Ordinal)
                || string.Equals(reason, Location, StringComparison.Ordinal)
                || string.Equals(reason, PcIdle, StringComparison.Ordinal);
        }
    }

    public sealed class SyncCategoryFlags
    {
        public bool Night { get; set; }
        public bool Audio { get; set; }
        public bool Work { get; set; }
        public bool Activity { get; set; }

        public SyncCategoryFlags()
        {
            Night = true;
            Audio = true;
            Work = true;
            Activity = true;
        }

        public SyncCategoryFlags(bool night, bool audio, bool work, bool activity)
        {
            Night = night;
            Audio = audio;
            Work = work;
            Activity = activity;
        }

        public static SyncCategoryFlags FromSettings(AppSettings settings)
        {
            if (settings == null)
            {
                return new SyncCategoryFlags(false, false, false, false);
            }
            return new SyncCategoryFlags(
                settings.SyncNightScheduleEnabled,
                settings.SyncAudioPreferencesEnabled,
                settings.SyncWorkGuardEnabled,
                settings.SyncActivityResetEnabled);
        }

        public SyncCategoryFlags Clone()
        {
            return new SyncCategoryFlags(Night, Audio, Work, Activity);
        }

        public SyncCategoryFlags IntersectWith(SyncCategoryFlags other)
        {
            if (other == null)
            {
                return new SyncCategoryFlags(false, false, false, false);
            }
            return new SyncCategoryFlags(
                Night && other.Night,
                Audio && other.Audio,
                Work && other.Work,
                Activity && other.Activity);
        }

        public bool HasAny()
        {
            return Night || Audio || Work || Activity;
        }
    }

    public sealed class PairInitReqPayload
    {
        public int Version { get; set; }
        public string Mode { get; set; }
        public string SessionId { get; set; }
        public byte[] ClientPubSec1 { get; set; }
        public byte[] ClientNonce { get; set; }
    }

    public sealed class PairInitRespPayload
    {
        public int Version { get; set; }
        public string SessionId { get; set; }
        public long ExpiresAtMs { get; set; }
        public byte[] HostPubSec1 { get; set; }
        public byte[] HostNonce { get; set; }
    }

    public sealed class PairRequestPayload
    {
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public string Platform { get; set; }
        public SyncCategoryFlags Flags { get; set; }

        public PairRequestPayload()
        {
            DeviceId = "";
            DeviceName = "";
            Platform = "";
            Flags = new SyncCategoryFlags();
        }
    }

    public sealed class PairResponsePayload
    {
        public bool Accepted { get; set; }
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public string Platform { get; set; }
        public int TcpPort { get; set; }
        public SyncCategoryFlags Flags { get; set; }

        public PairResponsePayload()
        {
            DeviceId = "";
            DeviceName = "";
            Platform = "windows";
            TcpPort = SyncConstants.DefaultTcpPort;
            Flags = new SyncCategoryFlags();
        }
    }

    public sealed class NightScheduleSyncData
    {
        public long UpdatedAtMs { get; set; }
        public string SourceDeviceId { get; set; }
        public bool ScheduleEnabled { get; set; }
        public int StartHour { get; set; }
        public int StartMinute { get; set; }
        public int DurationMinutes { get; set; }
        public int EnabledDaysMask { get; set; }
        public int PreWarningMinutes { get; set; }
        public string ReminderMessage { get; set; }

        public NightScheduleSyncData()
        {
            SourceDeviceId = "";
            ScheduleEnabled = true;
            StartHour = 1;
            StartMinute = 30;
            DurationMinutes = 60;
            EnabledDaysMask = 127;
            PreWarningMinutes = 5;
            ReminderMessage = "該去睡覺了";
        }
    }

    public sealed class AudioPrefsSyncData
    {
        public long UpdatedAtMs { get; set; }
        public string SourceDeviceId { get; set; }
        public string ReminderMode { get; set; }
        public int MusicVolumePercent { get; set; }
        public bool AutoMuteOnLock { get; set; }

        public AudioPrefsSyncData()
        {
            SourceDeviceId = "";
            ReminderMode = ReminderModePolicy.AudioOnlyName;
            MusicVolumePercent = AppSettings.DefaultMusicVolumePercent;
            AutoMuteOnLock = true;
        }
    }

    public sealed class WorkGuardSyncData
    {
        public long UpdatedAtMs { get; set; }
        public string SourceDeviceId { get; set; }
        public bool Enabled { get; set; }
        public int WorkStartHour { get; set; }
        public int WorkStartMinute { get; set; }
        public int WorkEndHour { get; set; }
        public int WorkEndMinute { get; set; }
        public int WorkDaysMask { get; set; }
        public int EyeIntervalMinutes { get; set; }
        public int EyeDurationSeconds { get; set; }
        public int SedentaryMultiplier { get; set; }
        public int SedentaryBreakMinutes { get; set; }

        public WorkGuardSyncData()
        {
            SourceDeviceId = "";
            Enabled = false;
            WorkStartHour = AppSettings.DefaultWorkStartHour;
            WorkStartMinute = AppSettings.DefaultWorkStartMinute;
            WorkEndHour = AppSettings.DefaultWorkEndHour;
            WorkEndMinute = AppSettings.DefaultWorkEndMinute;
            WorkDaysMask = 62;
            EyeIntervalMinutes = AppSettings.DefaultEyeCareIntervalMinutes;
            EyeDurationSeconds = AppSettings.DefaultEyeCareDurationSeconds;
            SedentaryMultiplier = AppSettings.DefaultSedentaryMultiplier;
            SedentaryBreakMinutes = AppSettings.DefaultSedentaryBreakMinutes;
        }
    }

    public sealed class StateExchangePayload
    {
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public long SentAtMs { get; set; }
        public SyncCategoryFlags Flags { get; set; }
        public long ActiveScheduledLockEndMs { get; set; }
        public bool RejectedNightLockActive { get; set; }
        public NightScheduleSyncData NightSchedule { get; set; }
        public AudioPrefsSyncData AudioPrefs { get; set; }
        public WorkGuardSyncData WorkGuard { get; set; }

        public StateExchangePayload()
        {
            DeviceId = "";
            DeviceName = "";
            Flags = new SyncCategoryFlags();
        }
    }

    public sealed class SyncAckPayload
    {
        public string DeviceId { get; set; }
        public List<string> AcceptedCategories { get; set; }
        public bool RejectedNightLockActive { get; set; }
        public long ActiveScheduledLockEndMs { get; set; }

        public SyncAckPayload()
        {
            DeviceId = "";
            AcceptedCategories = new List<string>();
        }
    }

    public sealed class ActivityResetPayload
    {
        public string DeviceId { get; set; }
        public string EventId { get; set; }
        public string Reason { get; set; }
        public long OccurredAtMs { get; set; }
        public SyncCategoryFlags Flags { get; set; }

        public ActivityResetPayload()
        {
            DeviceId = "";
            EventId = "";
            Reason = ActivityResetReason.Steps;
            Flags = new SyncCategoryFlags();
        }
    }

    public sealed class LockAlignPayload
    {
        public string DeviceId { get; set; }
        public long ActiveScheduledLockEndMs { get; set; }
        public string ReminderMessage { get; set; }
        public string WindowRange { get; set; }
        public SyncCategoryFlags Flags { get; set; }

        public LockAlignPayload()
        {
            DeviceId = "";
            ReminderMessage = "該去睡覺了";
            WindowRange = "";
            Flags = new SyncCategoryFlags();
        }
    }

    public sealed class UnpairPayload
    {
        public string DeviceId { get; set; }
        public string Reason { get; set; }

        public UnpairPayload()
        {
            DeviceId = "";
            Reason = "user_unpair";
        }
    }

    public sealed class ErrorPayload
    {
        public string Code { get; set; }
        public string Message { get; set; }

        public ErrorPayload()
        {
            Code = "";
            Message = "";
        }
    }

    public sealed class SyncQrPayload
    {
        public string Ip { get; private set; }
        public int Port { get; private set; }
        public string SessionIdHex { get; private set; }
        public byte[] TempPairKey { get; private set; }
        public long ExpiresEpochSec { get; private set; }

        public SyncQrPayload(string ip, int port, string sessionIdHex, byte[] tempPairKey, long expiresEpochSec)
        {
            if (string.IsNullOrWhiteSpace(ip)) throw new ArgumentException("IP is required.", "ip");
            if (port < AppSettings.MinSyncPort || port > AppSettings.MaxSyncPort) throw new ArgumentOutOfRangeException("port");
            if (string.IsNullOrWhiteSpace(sessionIdHex) || sessionIdHex.Length != 16) throw new ArgumentException("SessionId must be 16 hex chars.", "sessionIdHex");
            if (tempPairKey == null || tempPairKey.Length != 32) throw new ArgumentException("TempPairKey must be 32 bytes.", "tempPairKey");
            if (expiresEpochSec <= 0L) throw new ArgumentOutOfRangeException("expiresEpochSec");

            Ip = ip.Trim();
            Port = port;
            SessionIdHex = sessionIdHex.ToLowerInvariant();
            TempPairKey = new byte[32];
            Buffer.BlockCopy(tempPairKey, 0, TempPairKey, 0, 32);
            ExpiresEpochSec = expiresEpochSec;
        }

        public string ToUri()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "SE1|{0}|{1}|{2}|{3}|{4}",
                Ip,
                Port,
                SessionIdHex,
                SyncCrypto.Base64UrlEncode(TempPairKey),
                ExpiresEpochSec);
        }

        public static bool TryParseUri(string uri, bool allowLoopbackForTest, out SyncQrPayload payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(uri))
            {
                return false;
            }

            string[] parts = uri.Trim().Split('|');
            if (parts.Length != 6 || !string.Equals(parts[0], "SE1", StringComparison.Ordinal))
            {
                return false;
            }

            IPAddress ip;
            if (!IPAddress.TryParse(parts[1], out ip) || !SyncPlatformHelper.IsAllowedPeerAddress(ip, allowLoopbackForTest))
            {
                return false;
            }

            int port;
            if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || port < AppSettings.MinSyncPort || port > AppSettings.MaxSyncPort)
            {
                return false;
            }

            string sessionId = parts[3];
            byte[] sessionBytes;
            if (sessionId.Length != 16 || !SyncCrypto.TryHexToBytes(sessionId, out sessionBytes) || sessionBytes.Length != 8)
            {
                return false;
            }

            byte[] tempKey;
            if (parts[4].Length != 43 || !SyncCrypto.TryBase64UrlDecode(parts[4], out tempKey) || tempKey.Length != 32)
            {
                return false;
            }

            long expiresSec;
            if (!long.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out expiresSec) || expiresSec <= 0L)
            {
                return false;
            }

            payload = new SyncQrPayload(ip.ToString(), port, sessionId.ToLowerInvariant(), tempKey, expiresSec);
            return true;
        }
    }

    public sealed class PairingSessionInfo
    {
        public string SessionIdHex { get; private set; }
        public string QrUri { get; private set; }
        public string Pin6 { get; private set; }
        public string FormattedPin { get; private set; }
        public string HostIp { get; private set; }
        public int ListenPort { get; private set; }
        public DateTime ExpiresAtUtc { get; private set; }
        public int FailedAttempts { get; private set; }
        public bool IsLockedOut { get; private set; }

        public PairingSessionInfo(
            string sessionIdHex,
            string qrUri,
            string pin6,
            string hostIp,
            int listenPort,
            DateTime expiresAtUtc,
            int failedAttempts,
            bool isLockedOut)
        {
            SessionIdHex = sessionIdHex ?? "";
            QrUri = qrUri ?? "";
            Pin6 = pin6 ?? "";
            FormattedPin = SyncPlatformHelper.FormatPinForDisplay(Pin6);
            HostIp = hostIp ?? "";
            ListenPort = listenPort;
            ExpiresAtUtc = expiresAtUtc;
            FailedAttempts = failedAttempts;
            IsLockedOut = isLockedOut;
        }

        public int GetRemainingSeconds(DateTime utcNow)
        {
            TimeSpan rem = ExpiresAtUtc - utcNow;
            if (rem <= TimeSpan.Zero)
            {
                return 0;
            }
            return (int)Math.Ceiling(rem.TotalSeconds);
        }
    }

    public sealed class SyncStatusSnapshot
    {
        public SyncConnectionState State { get; private set; }
        public bool IsPaired { get; private set; }
        public string PeerDeviceId { get; private set; }
        public string PeerDeviceName { get; private set; }
        public string PeerLastIp { get; private set; }
        public string LocalIp { get; private set; }
        public int ListenPort { get; private set; }
        public string LastSyncUtc { get; private set; }
        public string LastErrorMessage { get; private set; }
        public bool IsTimeSkewError { get; private set; }
        public bool IsFirewallHintVisible { get; private set; }
        public PairingSessionInfo ActivePairingSession { get; private set; }

        public SyncStatusSnapshot(
            SyncConnectionState state,
            bool isPaired,
            string peerDeviceId,
            string peerDeviceName,
            string peerLastIp,
            string localIp,
            int listenPort,
            string lastSyncUtc,
            string lastErrorMessage,
            bool isTimeSkewError,
            bool isFirewallHintVisible,
            PairingSessionInfo activePairingSession)
        {
            State = state;
            IsPaired = isPaired;
            PeerDeviceId = peerDeviceId ?? "";
            PeerDeviceName = peerDeviceName ?? "";
            PeerLastIp = peerLastIp ?? "";
            LocalIp = localIp ?? "";
            ListenPort = listenPort;
            LastSyncUtc = lastSyncUtc ?? "";
            LastErrorMessage = lastErrorMessage ?? "";
            IsTimeSkewError = isTimeSkewError;
            IsFirewallHintVisible = isFirewallHintVisible;
            ActivePairingSession = activePairingSession;
        }
    }

    public sealed class SyncMergeResult
    {
        public List<string> AcceptedCategories { get; private set; }
        public bool SettingsChanged { get; private set; }
        public bool DeferredNightApplied { get; private set; }
        public bool RejectedNightLockActive { get; private set; }
        public long EffectiveAlignedLockEndMs { get; private set; }
        public long NightLockAlignEndMsToSend { get; private set; }

        public SyncMergeResult()
        {
            AcceptedCategories = new List<string>();
        }

        public void SetOutcomes(
            bool settingsChanged,
            bool deferredNightApplied,
            bool rejectedNightLockActive,
            long effectiveAlignedLockEndMs,
            long nightLockAlignEndMsToSend)
        {
            SettingsChanged = settingsChanged;
            DeferredNightApplied = deferredNightApplied;
            RejectedNightLockActive = rejectedNightLockActive;
            EffectiveAlignedLockEndMs = effectiveAlignedLockEndMs;
            NightLockAlignEndMsToSend = nightLockAlignEndMsToSend;
        }
    }

    public interface ISyncKeyProtector
    {
        string Protect(byte[] masterKey);
        bool TryUnprotect(string protectedBase64, out byte[] masterKey);
    }

    public sealed class DpapiSyncKeyProtector : ISyncKeyProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SleepEnforcer/SyncMasterKey/v1");

        public string Protect(byte[] masterKey)
        {
            if (masterKey == null || masterKey.Length != 32)
            {
                throw new ArgumentException("Master key must be 32 bytes.", "masterKey");
            }
            byte[] cipher = ProtectedData.Protect(masterKey, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(cipher);
        }

        public bool TryUnprotect(string protectedBase64, out byte[] masterKey)
        {
            masterKey = null;
            if (string.IsNullOrWhiteSpace(protectedBase64))
            {
                return false;
            }
            try
            {
                byte[] cipher = Convert.FromBase64String(protectedBase64.Trim());
                byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                if (plain == null || plain.Length != 32)
                {
                    return false;
                }
                masterKey = plain;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public static class SyncPlatformHelper
    {
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long ToEpochMs(DateTime utc)
        {
            DateTime normalized = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
            return (long)Math.Floor((normalized - UnixEpochUtc).TotalMilliseconds);
        }

        public static DateTime FromEpochMs(long epochMs)
        {
            return UnixEpochUtc.AddMilliseconds(epochMs);
        }

        public static long UtcNowEpochMs()
        {
            return ToEpochMs(DateTime.UtcNow);
        }

        public static string FormatPinForDisplay(string pin6)
        {
            if (string.IsNullOrEmpty(pin6))
            {
                return "";
            }
            if (pin6.Length == 6)
            {
                return pin6.Substring(0, 3) + " " + pin6.Substring(3, 3);
            }
            return pin6;
        }

        public static string SanitizeDisplayText(string raw, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(raw) || maxLength <= 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder();
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < maxLength; i++)
            {
                char ch = trimmed[i];
                if (!char.IsControl(ch) && !(ch >= '\uD800' && ch <= '\uDFFF') && ch != '\uFE0F')
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString().Trim();
        }

        public static IPAddress ExtractIpv4OrNull(IPAddress address)
        {
            if (address == null)
            {
                return null;
            }
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                return address;
            }
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                byte[] bytes = address.GetAddressBytes();
                if (bytes.Length == 16)
                {
                    bool isMapped = true;
                    for (int i = 0; i < 10; i++)
                    {
                        if (bytes[i] != 0)
                        {
                            isMapped = false;
                            break;
                        }
                    }
                    if (isMapped && bytes[10] == 0xFF && bytes[11] == 0xFF)
                    {
                        return new IPAddress(new byte[] { bytes[12], bytes[13], bytes[14], bytes[15] });
                    }
                }
            }
            return null;
        }

        public static bool IsRfc1918Ipv4(IPAddress address)
        {
            IPAddress ipv4 = ExtractIpv4OrNull(address);
            if (ipv4 == null)
            {
                return false;
            }
            byte[] b = ipv4.GetAddressBytes();
            if (b[0] == 10)
            {
                return true;
            }
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            {
                return true;
            }
            if (b[0] == 192 && b[1] == 168)
            {
                return true;
            }
            return false;
        }

        public static bool IsLoopbackIpv4(IPAddress address)
        {
            IPAddress ipv4 = ExtractIpv4OrNull(address);
            if (ipv4 == null)
            {
                return false;
            }
            return IPAddress.IsLoopback(ipv4);
        }

        public static bool IsAllowedPeerAddress(IPAddress address, bool allowLoopbackForTest)
        {
            if (IsRfc1918Ipv4(address))
            {
                return true;
            }
            if (allowLoopbackForTest && IsLoopbackIpv4(address))
            {
                return true;
            }
            return false;
        }

        public static List<IPAddress> GetLocalRfc1918Addresses()
        {
            List<IPAddress> results = new List<IPAddress>();
            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                        || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    IPInterfaceProperties props = ni.GetIPProperties();
                    if (props == null)
                    {
                        continue;
                    }

                    for (int j = 0; j < props.UnicastAddresses.Count; j++)
                    {
                        UnicastIPAddressInformation ua = props.UnicastAddresses[j];
                        if (ua != null && IsRfc1918Ipv4(ua.Address))
                        {
                            results.Add(ua.Address);
                        }
                    }
                }
            }
            catch
            {
            }
            return results;
        }

        public static List<IPAddress> GetLocalSubnetBroadcastAddresses()
        {
            List<IPAddress> broadcasts = new List<IPAddress>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface ni = interfaces[i];
                    if (ni.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                        || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    IPInterfaceProperties props = ni.GetIPProperties();
                    if (props == null)
                    {
                        continue;
                    }

                    for (int j = 0; j < props.UnicastAddresses.Count; j++)
                    {
                        UnicastIPAddressInformation ua = props.UnicastAddresses[j];
                        if (ua == null || !IsRfc1918Ipv4(ua.Address) || ua.IPv4Mask == null)
                        {
                            continue;
                        }
                        byte[] ipBytes = ua.Address.GetAddressBytes();
                        byte[] maskBytes = ua.IPv4Mask.GetAddressBytes();
                        if (ipBytes.Length == 4 && maskBytes.Length == 4)
                        {
                            byte[] bcast = new byte[4];
                            for (int k = 0; k < 4; k++)
                            {
                                bcast[k] = (byte)(ipBytes[k] | (byte)(~maskBytes[k]));
                            }
                            IPAddress bcastIp = new IPAddress(bcast);
                            string key = bcastIp.ToString();
                            if (seen.Add(key))
                            {
                                broadcasts.Add(bcastIp);
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return broadcasts;
        }

        public static string GetPrimaryLocalIpv4(bool allowLoopbackFallback)
        {
            List<IPAddress> rfc = GetLocalRfc1918Addresses();
            if (rfc.Count > 0)
            {
                return rfc[0].ToString();
            }
            return allowLoopbackFallback ? "127.0.0.1" : "";
        }
    }
}

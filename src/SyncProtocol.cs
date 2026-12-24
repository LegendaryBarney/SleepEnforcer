using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SleepEnforcer
{
    public static class SyncProtocol
    {
        private static readonly byte[] Sei1Magic = new byte[] { (byte)'S', (byte)'E', (byte)'I', (byte)'1' };
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static bool IsKnownMsgType(byte raw)
        {
            switch ((SyncMsgType)raw)
            {
                case SyncMsgType.PairRequest:
                case SyncMsgType.PairResponse:
                case SyncMsgType.StateExchange:
                case SyncMsgType.SyncDelta:
                case SyncMsgType.SyncAck:
                case SyncMsgType.ActivityReset:
                case SyncMsgType.LockAlign:
                case SyncMsgType.Unpair:
                case SyncMsgType.Ping:
                case SyncMsgType.Pong:
                case SyncMsgType.Error:
                    return true;
                default:
                    return false;
            }
        }

        public static byte[] BuildSei1Packet(SyncSeiType seiType, string json)
        {
            if (json == null) throw new ArgumentNullException("json");
            byte[] payload = StrictUtf8.GetBytes(json);
            if (payload.Length < 2 || payload.Length > SyncConstants.MaxSei1PayloadBytes)
            {
                throw new InvalidOperationException("SEI1 payload length out of bounds.");
            }
            byte[] packet = new byte[SyncConstants.Sei1HeaderBytes + payload.Length];
            Buffer.BlockCopy(Sei1Magic, 0, packet, 0, 4);
            packet[4] = SyncConstants.ProtocolVersion;
            packet[5] = (byte)seiType;
            SyncCrypto.WriteUInt32BE(packet, 6, (uint)payload.Length);
            Buffer.BlockCopy(payload, 0, packet, SyncConstants.Sei1HeaderBytes, payload.Length);
            return packet;
        }

        public static bool TryParseSei1Header(byte[] header10, out SyncSeiType seiType, out int payloadLen)
        {
            seiType = SyncSeiType.PairInitReq;
            payloadLen = 0;
            if (header10 == null || header10.Length != SyncConstants.Sei1HeaderBytes)
            {
                return false;
            }
            if (header10[0] != Sei1Magic[0] || header10[1] != Sei1Magic[1]
                || header10[2] != Sei1Magic[2] || header10[3] != Sei1Magic[3])
            {
                return false;
            }
            if (header10[4] != SyncConstants.ProtocolVersion)
            {
                return false;
            }
            if (header10[5] != (byte)SyncSeiType.PairInitReq && header10[5] != (byte)SyncSeiType.PairInitResp)
            {
                return false;
            }
            uint len = SyncCrypto.ReadUInt32BE(header10, 6);
            if (len < 2u || len > (uint)SyncConstants.MaxSei1PayloadBytes)
            {
                return false;
            }
            seiType = (SyncSeiType)header10[5];
            payloadLen = (int)len;
            return true;
        }

        public static bool ValidateJsonStructure(string json)
        {
            JsonValue val;
            return TryParseJson(json, out val);
        }

        public static string SerializePairInitReq(PairInitReqPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"v\":");
            sb.Append((p.Version <= 0 ? 1 : p.Version).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"mode\":");
            AppendJsonString(sb, p.Mode ?? "");
            sb.Append(",\"sessionId\":");
            AppendJsonString(sb, p.SessionId ?? "");
            sb.Append(",\"clientPub\":");
            AppendJsonString(sb, SyncCrypto.Base64UrlEncode(p.ClientPubSec1));
            sb.Append(",\"clientNonce\":");
            AppendJsonString(sb, SyncCrypto.Base64UrlEncode(p.ClientNonce));
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializePairInitReq(string json, out PairInitReqPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            long v;
            string mode;
            string sessionId;
            string clientPubB64;
            string clientNonceB64;
            if (!TryGetRequiredInt64(root, "v", out v) || v != 1L) return false;
            if (!TryGetRequiredString(root, "mode", out mode)) return false;
            if (!string.Equals(mode, "qr", StringComparison.Ordinal) && !string.Equals(mode, "pin", StringComparison.Ordinal)) return false;
            if (!TryGetOptionalString(root, "sessionId", out sessionId)) return false;
            if (!TryGetRequiredString(root, "clientPub", out clientPubB64)) return false;
            if (!TryGetRequiredString(root, "clientNonce", out clientNonceB64)) return false;

            byte[] pub;
            byte[] nonce;
            if (!SyncCrypto.TryBase64UrlDecode(clientPubB64, out pub) || pub.Length != 65 || pub[0] != 0x04) return false;
            if (!SyncCrypto.TryBase64UrlDecode(clientNonceB64, out nonce) || nonce.Length != 16) return false;

            result = new PairInitReqPayload
            {
                Version = (int)v,
                Mode = mode,
                SessionId = (sessionId ?? "").Trim().ToLowerInvariant(),
                ClientPubSec1 = pub,
                ClientNonce = nonce
            };
            return true;
        }

        public static string SerializePairInitResp(PairInitRespPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"v\":");
            sb.Append((p.Version <= 0 ? 1 : p.Version).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sessionId\":");
            AppendJsonString(sb, p.SessionId ?? "");
            sb.Append(",\"expiresAtMs\":");
            sb.Append(p.ExpiresAtMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"hostPub\":");
            AppendJsonString(sb, SyncCrypto.Base64UrlEncode(p.HostPubSec1));
            sb.Append(",\"hostNonce\":");
            AppendJsonString(sb, SyncCrypto.Base64UrlEncode(p.HostNonce));
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializePairInitResp(string json, out PairInitRespPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            long v;
            string sessionId;
            long expiresAtMs;
            string hostPubB64;
            string hostNonceB64;
            if (!TryGetRequiredInt64(root, "v", out v) || v != 1L) return false;
            if (!TryGetRequiredString(root, "sessionId", out sessionId) || sessionId.Length != 16) return false;
            if (!TryGetRequiredInt64(root, "expiresAtMs", out expiresAtMs) || expiresAtMs <= 0L) return false;
            if (!TryGetRequiredString(root, "hostPub", out hostPubB64)) return false;
            if (!TryGetRequiredString(root, "hostNonce", out hostNonceB64)) return false;

            byte[] pub;
            byte[] nonce;
            if (!SyncCrypto.TryBase64UrlDecode(hostPubB64, out pub) || pub.Length != 65 || pub[0] != 0x04) return false;
            if (!SyncCrypto.TryBase64UrlDecode(hostNonceB64, out nonce) || nonce.Length != 16) return false;

            result = new PairInitRespPayload
            {
                Version = (int)v,
                SessionId = sessionId.ToLowerInvariant(),
                ExpiresAtMs = expiresAtMs,
                HostPubSec1 = pub,
                HostNonce = nonce
            };
            return true;
        }

        public static string SerializePairRequest(PairRequestPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"deviceName\":");
            AppendJsonString(sb, SyncPlatformHelper.SanitizeDisplayText(p.DeviceName, AppSettings.MaxDeviceNameLength));
            sb.Append(",\"platform\":");
            AppendJsonString(sb, p.Platform ?? "");
            sb.Append(",\"flags\":");
            AppendFlags(sb, p.Flags ?? new SyncCategoryFlags());
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializePairRequest(string json, out PairRequestPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            string deviceName;
            string platform;
            SyncCategoryFlags flags;
            if (!TryGetRequiredString(root, "deviceId", out deviceId) || string.IsNullOrEmpty(deviceId)) return false;
            if (!TryGetRequiredString(root, "deviceName", out deviceName)) return false;
            if (!TryGetRequiredString(root, "platform", out platform)) return false;
            if (!TryGetFlags(root, "flags", out flags)) return false;

            result = new PairRequestPayload
            {
                DeviceId = deviceId.Trim().ToLowerInvariant(),
                DeviceName = SyncPlatformHelper.SanitizeDisplayText(deviceName, AppSettings.MaxDeviceNameLength),
                Platform = platform.Trim().ToLowerInvariant(),
                Flags = flags
            };
            return true;
        }

        public static string SerializePairResponse(PairResponsePayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"accepted\":");
            sb.Append(p.Accepted ? "true" : "false");
            sb.Append(",\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"deviceName\":");
            AppendJsonString(sb, SyncPlatformHelper.SanitizeDisplayText(p.DeviceName, AppSettings.MaxDeviceNameLength));
            sb.Append(",\"platform\":");
            AppendJsonString(sb, p.Platform ?? "windows");
            sb.Append(",\"tcpPort\":");
            sb.Append(p.TcpPort.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"flags\":");
            AppendFlags(sb, p.Flags ?? new SyncCategoryFlags());
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializePairResponse(string json, out PairResponsePayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            bool accepted;
            string deviceId;
            string deviceName;
            string platform;
            long tcpPort;
            SyncCategoryFlags flags;
            if (!TryGetRequiredBool(root, "accepted", out accepted)) return false;
            if (!TryGetRequiredString(root, "deviceId", out deviceId)) return false;
            if (!TryGetRequiredString(root, "deviceName", out deviceName)) return false;
            if (!TryGetRequiredString(root, "platform", out platform)) return false;
            if (!TryGetRequiredInt64(root, "tcpPort", out tcpPort) || tcpPort < AppSettings.MinSyncPort || tcpPort > AppSettings.MaxSyncPort) return false;
            if (!TryGetFlags(root, "flags", out flags)) return false;

            result = new PairResponsePayload
            {
                Accepted = accepted,
                DeviceId = (deviceId ?? "").Trim().ToLowerInvariant(),
                DeviceName = SyncPlatformHelper.SanitizeDisplayText(deviceName, AppSettings.MaxDeviceNameLength),
                Platform = (platform ?? "").Trim().ToLowerInvariant(),
                TcpPort = (int)tcpPort,
                Flags = flags
            };
            return true;
        }

        public static string SerializeNightSchedule(NightScheduleSyncData n)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"updatedAtMs\":");
            sb.Append(n.UpdatedAtMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sourceDeviceId\":");
            AppendJsonString(sb, n.SourceDeviceId ?? "");
            sb.Append(",\"scheduleEnabled\":");
            sb.Append(n.ScheduleEnabled ? "true" : "false");
            sb.Append(",\"startHour\":");
            sb.Append(n.StartHour.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"startMinute\":");
            sb.Append(n.StartMinute.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"durationMinutes\":");
            sb.Append(n.DurationMinutes.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"enabledDaysMask\":");
            sb.Append(n.EnabledDaysMask.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"preWarningMinutes\":");
            sb.Append(n.PreWarningMinutes.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"reminderMessage\":");
            AppendJsonString(sb, n.ReminderMessage ?? "");
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeNightSchedule(string json, out NightScheduleSyncData result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;
            return TryParseNightScheduleObject(root, out result);
        }

        public static string SerializeStateExchange(StateExchangePayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"deviceName\":");
            AppendJsonString(sb, SyncPlatformHelper.SanitizeDisplayText(p.DeviceName, AppSettings.MaxDeviceNameLength));
            sb.Append(",\"sentAtMs\":");
            sb.Append(p.SentAtMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"flags\":");
            AppendFlags(sb, p.Flags ?? new SyncCategoryFlags());
            sb.Append(",\"activeScheduledLockEndMs\":");
            sb.Append(p.ActiveScheduledLockEndMs.ToString(CultureInfo.InvariantCulture));
            if (p.RejectedNightLockActive)
            {
                sb.Append(",\"rejectedNightLockActive\":true");
            }

            if (p.NightSchedule != null)
            {
                sb.Append(",\"nightSchedule\":");
                sb.Append(SerializeNightSchedule(p.NightSchedule));
            }
            if (p.AudioPrefs != null)
            {
                sb.Append(",\"audioPrefs\":{\"updatedAtMs\":");
                sb.Append(p.AudioPrefs.UpdatedAtMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"sourceDeviceId\":");
                AppendJsonString(sb, p.AudioPrefs.SourceDeviceId ?? "");
                sb.Append(",\"reminderMode\":");
                AppendJsonString(sb, ReminderModePolicy.ToStorageName(ReminderModePolicy.ParseOrDefault(p.AudioPrefs.ReminderMode)));
                sb.Append(",\"musicVolumePercent\":");
                sb.Append(p.AudioPrefs.MusicVolumePercent.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"autoMuteOnLock\":");
                sb.Append(p.AudioPrefs.AutoMuteOnLock ? "true" : "false");
                sb.Append('}');
            }
            if (p.WorkGuard != null)
            {
                sb.Append(",\"workGuard\":{\"updatedAtMs\":");
                sb.Append(p.WorkGuard.UpdatedAtMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"sourceDeviceId\":");
                AppendJsonString(sb, p.WorkGuard.SourceDeviceId ?? "");
                sb.Append(",\"enabled\":");
                sb.Append(p.WorkGuard.Enabled ? "true" : "false");
                sb.Append(",\"workStartHour\":");
                sb.Append(AppSettings.DefaultWorkStartHour.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"workStartMinute\":");
                sb.Append(AppSettings.DefaultWorkStartMinute.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"workEndHour\":");
                sb.Append(AppSettings.DefaultWorkEndHour.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"workEndMinute\":");
                sb.Append(AppSettings.DefaultWorkEndMinute.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"workDaysMask\":62");
                sb.Append(",\"eyeIntervalMinutes\":");
                sb.Append(p.WorkGuard.EyeIntervalMinutes.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"eyeDurationSeconds\":");
                sb.Append(p.WorkGuard.EyeDurationSeconds.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"sedentaryMultiplier\":");
                sb.Append(p.WorkGuard.SedentaryMultiplier.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"sedentaryBreakMinutes\":");
                sb.Append(p.WorkGuard.SedentaryBreakMinutes.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }

            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeStateExchange(string json, out StateExchangePayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            string deviceName;
            long sentAtMs;
            SyncCategoryFlags flags;
            long activeLockEndMs;
            if (!TryGetRequiredString(root, "deviceId", out deviceId) || string.IsNullOrEmpty(deviceId)) return false;
            if (!TryGetOptionalString(root, "deviceName", out deviceName)) return false;
            if (!TryGetRequiredInt64(root, "sentAtMs", out sentAtMs)) return false;
            if (!TryGetFlags(root, "flags", out flags)) return false;
            if (!TryGetRequiredInt64(root, "activeScheduledLockEndMs", out activeLockEndMs)) return false;

            bool rejectedNightLockActive;
            if (!TryGetOptionalBool(root, "rejectedNightLockActive", false, out rejectedNightLockActive)) return false;

            NightScheduleSyncData night = null;
            JsonValue nightNode;
            if (root.ObjectValue.TryGetValue("nightSchedule", out nightNode) && nightNode.Kind != JsonKind.Null)
            {
                if (nightNode.Kind != JsonKind.Object || !TryParseNightScheduleObject(nightNode, out night)) return false;
            }

            AudioPrefsSyncData audio = null;
            JsonValue audioNode;
            if (root.ObjectValue.TryGetValue("audioPrefs", out audioNode) && audioNode.Kind != JsonKind.Null)
            {
                if (audioNode.Kind != JsonKind.Object || !TryParseAudioPrefsObject(audioNode, out audio)) return false;
            }

            WorkGuardSyncData work = null;
            JsonValue workNode;
            if (root.ObjectValue.TryGetValue("workGuard", out workNode) && workNode.Kind != JsonKind.Null)
            {
                if (workNode.Kind != JsonKind.Object || !TryParseWorkGuardObject(workNode, out work)) return false;
            }

            result = new StateExchangePayload
            {
                DeviceId = deviceId.Trim().ToLowerInvariant(),
                DeviceName = SyncPlatformHelper.SanitizeDisplayText(deviceName, AppSettings.MaxDeviceNameLength),
                SentAtMs = sentAtMs,
                Flags = flags,
                ActiveScheduledLockEndMs = activeLockEndMs,
                RejectedNightLockActive = rejectedNightLockActive,
                NightSchedule = night,
                AudioPrefs = audio,
                WorkGuard = work
            };
            return true;
        }

        public static string SerializeSyncAck(SyncAckPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"acceptedCategories\":[");
            if (p.AcceptedCategories != null)
            {
                for (int i = 0; i < p.AcceptedCategories.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    AppendJsonString(sb, p.AcceptedCategories[i] ?? "");
                }
            }
            sb.Append("],\"rejectedNightLockActive\":");
            sb.Append(p.RejectedNightLockActive ? "true" : "false");
            sb.Append(",\"activeScheduledLockEndMs\":");
            sb.Append(p.ActiveScheduledLockEndMs.ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeSyncAck(string json, out SyncAckPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            bool rejected;
            long activeLockEndMs;
            if (!TryGetRequiredString(root, "deviceId", out deviceId)) return false;
            if (!TryGetRequiredBool(root, "rejectedNightLockActive", out rejected)) return false;
            if (!TryGetRequiredInt64(root, "activeScheduledLockEndMs", out activeLockEndMs)) return false;

            List<string> cats = new List<string>();
            JsonValue catsNode;
            if (!root.ObjectValue.TryGetValue("acceptedCategories", out catsNode) || catsNode.Kind != JsonKind.Array)
            {
                return false;
            }
            for (int i = 0; i < catsNode.ArrayValue.Count; i++)
            {
                if (catsNode.ArrayValue[i].Kind != JsonKind.String) return false;
                cats.Add(catsNode.ArrayValue[i].StringValue);
            }

            result = new SyncAckPayload
            {
                DeviceId = (deviceId ?? "").Trim().ToLowerInvariant(),
                AcceptedCategories = cats,
                RejectedNightLockActive = rejected,
                ActiveScheduledLockEndMs = activeLockEndMs
            };
            return true;
        }

        public static string SerializeActivityReset(ActivityResetPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"eventId\":");
            AppendJsonString(sb, p.EventId ?? "");
            sb.Append(",\"reason\":");
            AppendJsonString(sb, p.Reason ?? "");
            sb.Append(",\"occurredAtMs\":");
            sb.Append(p.OccurredAtMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"flags\":");
            AppendFlags(sb, p.Flags ?? new SyncCategoryFlags());
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeActivityReset(string json, out ActivityResetPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            string eventId;
            string reason;
            long occurredAtMs;
            SyncCategoryFlags flags;
            if (!TryGetRequiredString(root, "deviceId", out deviceId) || string.IsNullOrEmpty(deviceId)) return false;
            if (!TryGetRequiredString(root, "eventId", out eventId) || string.IsNullOrEmpty(eventId)) return false;
            if (!TryGetRequiredString(root, "reason", out reason) || !ActivityResetReason.IsValid(reason)) return false;
            if (!TryGetRequiredInt64(root, "occurredAtMs", out occurredAtMs) || occurredAtMs <= 0L) return false;
            if (!TryGetFlags(root, "flags", out flags)) return false;

            result = new ActivityResetPayload
            {
                DeviceId = deviceId.Trim().ToLowerInvariant(),
                EventId = eventId.Trim().ToLowerInvariant(),
                Reason = reason,
                OccurredAtMs = occurredAtMs,
                Flags = flags
            };
            return true;
        }

        public static string SerializeLockAlign(LockAlignPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"activeScheduledLockEndMs\":");
            sb.Append(p.ActiveScheduledLockEndMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"reminderMessage\":");
            AppendJsonString(sb, p.ReminderMessage ?? "");
            sb.Append(",\"windowRange\":");
            AppendJsonString(sb, p.WindowRange ?? "");
            sb.Append(",\"flags\":");
            AppendFlags(sb, p.Flags ?? new SyncCategoryFlags());
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeLockAlign(string json, out LockAlignPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            long activeLockEndMs;
            string reminderMessage;
            string windowRange;
            SyncCategoryFlags flags;
            if (!TryGetRequiredString(root, "deviceId", out deviceId) || string.IsNullOrEmpty(deviceId)) return false;
            if (!TryGetRequiredInt64(root, "activeScheduledLockEndMs", out activeLockEndMs)) return false;
            if (!TryGetOptionalString(root, "reminderMessage", out reminderMessage)) return false;
            if (!TryGetOptionalString(root, "windowRange", out windowRange)) return false;
            if (!TryGetFlags(root, "flags", out flags)) return false;

            result = new LockAlignPayload
            {
                DeviceId = deviceId.Trim().ToLowerInvariant(),
                ActiveScheduledLockEndMs = activeLockEndMs,
                ReminderMessage = reminderMessage ?? "",
                WindowRange = windowRange ?? "",
                Flags = flags
            };
            return true;
        }

        public static string SerializeUnpair(UnpairPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"deviceId\":");
            AppendJsonString(sb, p.DeviceId ?? "");
            sb.Append(",\"reason\":");
            AppendJsonString(sb, p.Reason ?? "user_unpair");
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeUnpair(string json, out UnpairPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string deviceId;
            string reason;
            if (!TryGetRequiredString(root, "deviceId", out deviceId)) return false;
            if (!TryGetOptionalString(root, "reason", out reason)) return false;

            result = new UnpairPayload
            {
                DeviceId = (deviceId ?? "").Trim().ToLowerInvariant(),
                Reason = reason ?? ""
            };
            return true;
        }

        public static string SerializeError(ErrorPayload p)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"code\":");
            AppendJsonString(sb, p.Code ?? "");
            sb.Append(",\"message\":");
            AppendJsonString(sb, p.Message ?? "");
            sb.Append('}');
            return sb.ToString();
        }

        public static bool TryDeserializeError(string json, out ErrorPayload result)
        {
            result = null;
            JsonValue root;
            if (!TryParseJsonObject(json, out root)) return false;

            string code;
            string message;
            if (!TryGetRequiredString(root, "code", out code)) return false;
            if (!TryGetOptionalString(root, "message", out message)) return false;

            result = new ErrorPayload { Code = code ?? "", Message = message ?? "" };
            return true;
        }

        public static string SerializeEmptyObject()
        {
            return "{}";
        }

        private static void AppendFlags(StringBuilder sb, SyncCategoryFlags flags)
        {
            sb.Append("{\"night\":");
            sb.Append(flags.Night ? "true" : "false");
            sb.Append(",\"audio\":");
            sb.Append(flags.Audio ? "true" : "false");
            sb.Append(",\"work\":");
            sb.Append(flags.Work ? "true" : "false");
            sb.Append(",\"activity\":");
            sb.Append(flags.Activity ? "true" : "false");
            sb.Append('}');
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (value != null)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                sb.Append("\\u");
                                sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        private static bool TryParseNightScheduleObject(JsonValue node, out NightScheduleSyncData result)
        {
            result = null;
            long updatedAtMs;
            string sourceId;
            bool enabled;
            long startH;
            long startM;
            long duration;
            long mask;
            long preWarn;
            string message;

            if (!TryGetRequiredInt64(node, "updatedAtMs", out updatedAtMs)) return false;
            if (!TryGetOptionalString(node, "sourceDeviceId", out sourceId)) return false;
            if (!TryGetRequiredBool(node, "scheduleEnabled", out enabled)) return false;
            if (!TryGetRequiredInt64(node, "startHour", out startH) || startH < 0 || startH > 23) return false;
            if (!TryGetRequiredInt64(node, "startMinute", out startM) || startM < 0 || startM > 59) return false;
            if (!TryGetRequiredInt64(node, "durationMinutes", out duration)) return false;
            if (!TryGetRequiredInt64(node, "enabledDaysMask", out mask) || mask < 0 || mask > 127) return false;
            if (!TryGetRequiredInt64(node, "preWarningMinutes", out preWarn)) return false;
            if (!TryGetOptionalString(node, "reminderMessage", out message)) return false;

            result = new NightScheduleSyncData
            {
                UpdatedAtMs = updatedAtMs < 0L ? 0L : updatedAtMs,
                SourceDeviceId = (sourceId ?? "").Trim().ToLowerInvariant(),
                ScheduleEnabled = enabled,
                StartHour = (int)startH,
                StartMinute = (int)startM,
                DurationMinutes = ClampToRange(duration, AppSettings.MinDurationMinutes, AppSettings.MaxDurationMinutes),
                EnabledDaysMask = (int)mask,
                PreWarningMinutes = (preWarn < 0 || preWarn > 60) ? 5 : (int)preWarn,
                ReminderMessage = message ?? ""
            };
            return true;
        }

        private static bool TryParseAudioPrefsObject(JsonValue node, out AudioPrefsSyncData result)
        {
            result = null;
            long updatedAtMs;
            string sourceId;
            string mode;
            long vol;
            bool autoMute;

            if (!TryGetRequiredInt64(node, "updatedAtMs", out updatedAtMs)) return false;
            if (!TryGetOptionalString(node, "sourceDeviceId", out sourceId)) return false;
            if (!TryGetRequiredString(node, "reminderMode", out mode)) return false;
            if (!TryGetRequiredInt64(node, "musicVolumePercent", out vol)) return false;
            if (!TryGetRequiredBool(node, "autoMuteOnLock", out autoMute)) return false;

            result = new AudioPrefsSyncData
            {
                UpdatedAtMs = updatedAtMs < 0L ? 0L : updatedAtMs,
                SourceDeviceId = (sourceId ?? "").Trim().ToLowerInvariant(),
                ReminderMode = ReminderModePolicy.ToStorageName(ReminderModePolicy.ParseOrDefault(mode)),
                MusicVolumePercent = ClampToRange(vol, AppSettings.MinMusicVolumePercent, AppSettings.MaxMusicVolumePercent),
                AutoMuteOnLock = autoMute
            };
            return true;
        }

        private static bool TryParseWorkGuardObject(JsonValue node, out WorkGuardSyncData result)
        {
            result = null;
            long updatedAtMs;
            string sourceId;
            bool enabled;
            long eyeInt;
            long eyeDur;
            long mult;
            long breakMin;
            if (!TryGetRequiredInt64(node, "updatedAtMs", out updatedAtMs)) return false;
            if (!TryGetOptionalString(node, "sourceDeviceId", out sourceId)) return false;
            if (!TryGetRequiredBool(node, "enabled", out enabled)) return false;
            if (!TryIgnoreOptionalLegacyInt64(node, "workStartHour")) return false;
            if (!TryIgnoreOptionalLegacyInt64(node, "workStartMinute")) return false;
            if (!TryIgnoreOptionalLegacyInt64(node, "workEndHour")) return false;
            if (!TryIgnoreOptionalLegacyInt64(node, "workEndMinute")) return false;
            if (!TryIgnoreOptionalLegacyInt64(node, "workDaysMask")) return false;
            if (!TryGetRequiredInt64(node, "eyeIntervalMinutes", out eyeInt)) return false;
            if (!TryGetRequiredInt64(node, "eyeDurationSeconds", out eyeDur)) return false;
            if (!TryGetRequiredInt64(node, "sedentaryMultiplier", out mult)) return false;
            if (!TryGetRequiredInt64(node, "sedentaryBreakMinutes", out breakMin)) return false;

            result = new WorkGuardSyncData
            {
                UpdatedAtMs = updatedAtMs < 0L ? 0L : updatedAtMs,
                SourceDeviceId = (sourceId ?? "").Trim().ToLowerInvariant(),
                Enabled = enabled,
                WorkStartHour = AppSettings.DefaultWorkStartHour,
                WorkStartMinute = AppSettings.DefaultWorkStartMinute,
                WorkEndHour = AppSettings.DefaultWorkEndHour,
                WorkEndMinute = AppSettings.DefaultWorkEndMinute,
                WorkDaysMask = 62,
                EyeIntervalMinutes = ClampToRange(eyeInt, AppSettings.MinEyeCareIntervalMinutes, AppSettings.MaxEyeCareIntervalMinutes),
                EyeDurationSeconds = ClampToRange(eyeDur, AppSettings.MinEyeCareDurationSeconds, AppSettings.MaxEyeCareDurationSeconds),
                SedentaryMultiplier = ClampToRange(mult, AppSettings.MinSedentaryMultiplier, AppSettings.MaxSedentaryMultiplier),
                SedentaryBreakMinutes = ClampToRange(breakMin, AppSettings.MinSedentaryBreakMinutes, AppSettings.MaxSedentaryBreakMinutes)
            };
            return true;
        }

        private static int ClampToRange(long value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return (int)value;
        }

        private static bool TryGetFlags(JsonValue parent, string key, out SyncCategoryFlags flags)
        {
            flags = null;
            JsonValue node;
            if (!parent.ObjectValue.TryGetValue(key, out node) || node.Kind != JsonKind.Object)
            {
                return false;
            }
            bool night;
            bool audio;
            bool work;
            bool activity;
            if (!TryGetRequiredBool(node, "night", out night)) return false;
            if (!TryGetRequiredBool(node, "audio", out audio)) return false;
            if (!TryGetRequiredBool(node, "work", out work)) return false;
            if (!TryGetRequiredBool(node, "activity", out activity)) return false;
            flags = new SyncCategoryFlags(night, audio, work, activity);
            return true;
        }

        private static bool TryGetRequiredBool(JsonValue obj, string key, out bool value)
        {
            value = false;
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind != JsonKind.Bool)
            {
                return false;
            }
            value = node.BoolValue;
            return true;
        }

        private static bool TryGetOptionalBool(JsonValue obj, string key, bool defaultValue, out bool value)
        {
            value = defaultValue;
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind == JsonKind.Null)
            {
                return true;
            }
            if (node.Kind != JsonKind.Bool)
            {
                return false;
            }
            value = node.BoolValue;
            return true;
        }

        private static bool TryIgnoreOptionalLegacyInt64(JsonValue obj, string key)
        {
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind == JsonKind.Null)
            {
                return true;
            }
            return node.Kind == JsonKind.Integer;
        }

        private static bool TryGetRequiredInt64(JsonValue obj, string key, out long value)
        {
            value = 0L;
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind != JsonKind.Integer)
            {
                return false;
            }
            value = node.IntValue;
            return true;
        }

        private static bool TryGetRequiredString(JsonValue obj, string key, out string value)
        {
            value = null;
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind != JsonKind.String)
            {
                return false;
            }
            value = node.StringValue;
            return true;
        }

        private static bool TryGetOptionalString(JsonValue obj, string key, out string value)
        {
            value = "";
            JsonValue node;
            if (!obj.ObjectValue.TryGetValue(key, out node) || node.Kind == JsonKind.Null)
            {
                return true;
            }
            if (node.Kind != JsonKind.String)
            {
                return false;
            }
            value = node.StringValue;
            return true;
        }

        private static bool TryParseJsonObject(string json, out JsonValue root)
        {
            if (!TryParseJson(json, out root))
            {
                return false;
            }
            return root.Kind == JsonKind.Object;
        }

        private static bool TryParseJson(string json, out JsonValue root)
        {
            root = null;
            if (string.IsNullOrEmpty(json) || json.Length > SyncConstants.MaxJsonStringLength * 2)
            {
                return false;
            }
            JsonParser parser = new JsonParser(json, SyncConstants.MaxJsonDepth, SyncConstants.MaxJsonStringLength);
            if (!parser.TryParseRoot(out root))
            {
                root = null;
                return false;
            }
            return true;
        }

        private enum JsonKind
        {
            Null,
            Bool,
            Integer,
            Number,
            String,
            Array,
            Object
        }

        private sealed class JsonValue
        {
            public JsonKind Kind;
            public bool BoolValue;
            public long IntValue;
            public string StringValue;
            public List<JsonValue> ArrayValue;
            public Dictionary<string, JsonValue> ObjectValue;
        }

        private sealed class JsonParser
        {
            private readonly string _text;
            private readonly int _maxDepth;
            private readonly int _maxStringLen;
            private int _pos;

            public JsonParser(string text, int maxDepth, int maxStringLen)
            {
                _text = text;
                _maxDepth = maxDepth;
                _maxStringLen = maxStringLen;
                _pos = 0;
            }

            public bool TryParseRoot(out JsonValue value)
            {
                SkipWhitespace();
                if (!TryParseValue(0, out value))
                {
                    return false;
                }
                SkipWhitespace();
                return _pos == _text.Length;
            }

            private bool TryParseValue(int depth, out JsonValue value)
            {
                value = null;
                if (depth > _maxDepth || _pos >= _text.Length)
                {
                    return false;
                }

                char c = _text[_pos];
                if (c == '{') return TryParseObject(depth + 1, out value);
                if (c == '[') return TryParseArray(depth + 1, out value);
                if (c == '"')
                {
                    string s;
                    if (!TryParseString(out s)) return false;
                    value = new JsonValue { Kind = JsonKind.String, StringValue = s };
                    return true;
                }
                if (c == 't')
                {
                    if (!ConsumeLiteral("true")) return false;
                    value = new JsonValue { Kind = JsonKind.Bool, BoolValue = true };
                    return true;
                }
                if (c == 'f')
                {
                    if (!ConsumeLiteral("false")) return false;
                    value = new JsonValue { Kind = JsonKind.Bool, BoolValue = false };
                    return true;
                }
                if (c == 'n')
                {
                    if (!ConsumeLiteral("null")) return false;
                    value = new JsonValue { Kind = JsonKind.Null };
                    return true;
                }
                if (c == '-' || (c >= '0' && c <= '9'))
                {
                    return TryParseNumber(out value);
                }
                return false;
            }

            private bool TryParseObject(int depth, out JsonValue value)
            {
                value = null;
                if (depth > _maxDepth) return false;
                _pos++; // '{'
                SkipWhitespace();
                Dictionary<string, JsonValue> map = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
                if (_pos < _text.Length && _text[_pos] == '}')
                {
                    _pos++;
                    value = new JsonValue { Kind = JsonKind.Object, ObjectValue = map };
                    return true;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != '"') return false;
                    string key;
                    if (!TryParseString(out key)) return false;
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] != ':') return false;
                    _pos++;
                    SkipWhitespace();
                    JsonValue item;
                    if (!TryParseValue(depth, out item)) return false;
                    if (map.ContainsKey(key)) return false;
                    map[key] = item;
                    SkipWhitespace();
                    if (_pos >= _text.Length) return false;
                    if (_text[_pos] == '}')
                    {
                        _pos++;
                        value = new JsonValue { Kind = JsonKind.Object, ObjectValue = map };
                        return true;
                    }
                    if (_text[_pos] != ',') return false;
                    _pos++;
                }
            }

            private bool TryParseArray(int depth, out JsonValue value)
            {
                value = null;
                if (depth > _maxDepth) return false;
                _pos++; // '['
                SkipWhitespace();
                List<JsonValue> list = new List<JsonValue>();
                if (_pos < _text.Length && _text[_pos] == ']')
                {
                    _pos++;
                    value = new JsonValue { Kind = JsonKind.Array, ArrayValue = list };
                    return true;
                }

                while (true)
                {
                    SkipWhitespace();
                    JsonValue item;
                    if (!TryParseValue(depth, out item)) return false;
                    list.Add(item);
                    SkipWhitespace();
                    if (_pos >= _text.Length) return false;
                    if (_text[_pos] == ']')
                    {
                        _pos++;
                        value = new JsonValue { Kind = JsonKind.Array, ArrayValue = list };
                        return true;
                    }
                    if (_text[_pos] != ',') return false;
                    _pos++;
                }
            }

            private bool TryParseString(out string result)
            {
                result = null;
                if (_pos >= _text.Length || _text[_pos] != '"') return false;
                _pos++;
                StringBuilder sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    char c = _text[_pos++];
                    if (c == '"')
                    {
                        result = sb.ToString();
                        return true;
                    }
                    if (c < 0x20)
                    {
                        return false;
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _text.Length) return false;
                        char esc = _text[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                {
                                    int codeUnit;
                                    if (!TryParseHex4(out codeUnit)) return false;
                                    if (codeUnit >= 0xD800 && codeUnit <= 0xDBFF)
                                    {
                                        if (_pos + 6 > _text.Length || _text[_pos] != '\\' || _text[_pos + 1] != 'u')
                                        {
                                            return false;
                                        }
                                        _pos += 2;
                                        int low;
                                        if (!TryParseHex4(out low) || low < 0xDC00 || low > 0xDFFF)
                                        {
                                            return false;
                                        }
                                        sb.Append((char)codeUnit);
                                        sb.Append((char)low);
                                    }
                                    else if (codeUnit >= 0xDC00 && codeUnit <= 0xDFFF)
                                    {
                                        return false;
                                    }
                                    else
                                    {
                                        sb.Append((char)codeUnit);
                                    }
                                }
                                break;
                            default:
                                return false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    if (sb.Length > _maxStringLen)
                    {
                        return false;
                    }
                }
                return false;
            }

            private bool TryParseHex4(out int value)
            {
                value = 0;
                if (_pos + 4 > _text.Length) return false;
                int acc = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = _text[_pos++];
                    int nibble;
                    if (c >= '0' && c <= '9') nibble = c - '0';
                    else if (c >= 'a' && c <= 'f') nibble = c - 'a' + 10;
                    else if (c >= 'A' && c <= 'F') nibble = c - 'A' + 10;
                    else return false;
                    acc = (acc << 4) | nibble;
                }
                value = acc;
                return true;
            }

            private bool TryParseNumber(out JsonValue value)
            {
                value = null;
                int start = _pos;
                if (_text[_pos] == '-')
                {
                    _pos++;
                    if (_pos >= _text.Length) return false;
                }

                if (_text[_pos] == '0')
                {
                    _pos++;
                    if (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        return false;
                    }
                }
                else if (_text[_pos] >= '1' && _text[_pos] <= '9')
                {
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                    }
                }
                else
                {
                    return false;
                }

                bool isFloat = false;
                if (_pos < _text.Length && _text[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (_pos >= _text.Length || _text[_pos] < '0' || _text[_pos] > '9') return false;
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                    }
                }
                if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-')) _pos++;
                    if (_pos >= _text.Length || _text[_pos] < '0' || _text[_pos] > '9') return false;
                    while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
                    {
                        _pos++;
                    }
                }

                string token = _text.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long parsed;
                    if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed))
                    {
                        value = new JsonValue { Kind = JsonKind.Integer, IntValue = parsed };
                        return true;
                    }
                    return false;
                }

                double unused;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out unused))
                {
                    value = new JsonValue { Kind = JsonKind.Number };
                    return true;
                }
                return false;
            }

            private bool ConsumeLiteral(string literal)
            {
                if (_pos + literal.Length > _text.Length) return false;
                for (int i = 0; i < literal.Length; i++)
                {
                    if (_text[_pos + i] != literal[i]) return false;
                }
                _pos += literal.Length;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }
    }
}

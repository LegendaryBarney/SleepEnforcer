using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SleepEnforcer.Tests
{
    internal static class SyncAndQrTestProgram
    {
        private static int _passed;
        private static int _failed;

        private sealed class FakeKeyProtector : ISyncKeyProtector
        {
            public string Protect(byte[] masterKey)
            {
                return "FAKE:" + Convert.ToBase64String(masterKey);
            }

            public bool TryUnprotect(string protectedBase64, out byte[] masterKey)
            {
                masterKey = null;
                if (string.IsNullOrEmpty(protectedBase64) || !protectedBase64.StartsWith("FAKE:", StringComparison.Ordinal))
                {
                    return false;
                }
                byte[] decoded = Convert.FromBase64String(protectedBase64.Substring(5));
                if (decoded.Length != 32) return false;
                masterKey = decoded;
                return true;
            }
        }

        private static int Main()
        {
            RunTest("AppSettings: Sync defaults, Clone, Sanitize, and JSON round-trip", TestSettingsSyncRoundTripAndSanitize);
            RunTest("AppSettings: Legacy v2.2.0 and v2.3.0 JSON upgrade losslessly", TestSettingsLegacyUpgrade);
            RunTest("DPAPI: DpapiSyncKeyProtector round-trip and tamper rejection", TestDpapiProtector);

            RunTest("SyncCrypto: Base64url, hex, BE helpers, and constant-time compare", TestCryptoEncodings);
            RunTest("SyncCrypto: Fixed cross-platform test vector (§5.6) SES1 & keys", TestFixedCrossPlatformVector);
            RunTest("SyncCrypto: SEC1 <-> CNG ECK1 conversion & NIST P-256 ECDH SHA256(Zx)", TestEcdhConversionAndNistGVector);
            RunTest("SyncCrypto: SES1 tamper, clock skew, and nonce replay cache", TestSes1SecurityChecks);
            RunTest("SyncCrypto: UDP SEP1/SEB1 build, verify, and tamper drop", TestUdpPacketSecurity);

            RunTest("SyncProtocol: SEI1 framing and all JSON payload round-trips", TestProtocolRoundTrips);
            RunTest("SyncProtocol: Strict JSON parser rejects depth, surrogates, dup keys, trailing junk", TestProtocolStrictJsonRejection);

            RunTest("SyncQrPayload: SE1 URI round-trip and RFC1918 / format validation", TestQrPayloadValidation);
            RunTest("SyncPlatformHelper: RFC1918 and IPv4-mapped IPv6 checks", TestRfc1918Checks);

            RunTest("ConflictResolver: Strict category intersection and deterministic LWW", TestConflictIntersectionAndLww);
            RunTest("ConflictResolver: Night lock anti-regret, deferred apply, and LockAlign 8h cap", TestConflictNightAntiRegretAndAlign);
            RunTest("ConflictResolver: ActivityReset validation", TestConflictActivityResetValidation);

            RunTest("SyncCoordinator: End-to-end QR pairing, live SyncDelta, and ActivityReset over loopback", TestEndToEndQrPairingAndSync);
            RunTest("SyncCoordinator: PIN pairing and 5-failure lockout", TestPinPairingAndFiveFailureLockout);
            RunTest("SyncCoordinator: Night lock downgrade rejection pushes LockAlign over loopback", TestLoopbackNightLockRejection);
            RunTest("SyncCoordinator: StateExchange reconnect convergence, Unpair, and time skew", TestReconnectUnpairAndTimeSkew);
            RunTest("SyncCoordinator: Loopback UDP SEP1 probe -> unicast SEB1 reply", TestLoopbackUdpDiscovery);
            RunTest("SyncCoordinator: Non-RFC1918 loopback rejected when test flag false", TestDisallowLoopbackInProdMode);
            RunTest("SyncProtocol: rejectedNightLockActive optional & legacy WorkGuard 5-key compat", TestProtocolRejectedFlagAndLegacyWorkGuardCompat);
            RunTest("SyncCoordinator: 0 vs 0 initial convergence stamping & LastSyncUtcUpdated event", TestZeroVsZeroInitialConvergenceAndLastSyncEvent);
            RunTest("SyncCoordinator: 45s liveness window, EOF non-offline, and pending local push", TestLiveness45sWindowEofNonOfflineAndPendingPush);

            RunTest("QrCodeEncoder: Versions 1-10 capacity, format/version BCH, RS syndromes, and Bitmap", TestQrCodeEncoderFull);

            Console.WriteLine();
            Console.WriteLine("Sync & QR Results: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void AssertTrue(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(string.Format("{0} (expected={1}, actual={2})", message, expected, actual));
            }
        }

        private static void TestSettingsSyncRoundTripAndSanitize()
        {
            AppSettings s = new AppSettings();
            AssertEqual(16, s.DeviceId.Length, "DeviceId should be 16 hex chars");
            AssertEqual(false, s.SyncPaired, "Default SyncPaired false");
            AssertEqual(true, s.SyncNightScheduleEnabled, "Default Night sync true");
            AssertEqual(true, s.SyncAudioPreferencesEnabled, "Default Audio sync true");
            AssertEqual(true, s.SyncWorkGuardEnabled, "Default Work sync true");
            AssertEqual(true, s.SyncActivityResetEnabled, "Default Activity sync true");
            AssertEqual(47821, s.SyncListenPort, "Default TCP port 47821");

            s.SyncPaired = true;
            s.SyncPeerDeviceId = "9f8e7d6c5b4a3210";
            s.SyncPeerDeviceName = "Galaxy S24";
            s.SyncPeerLastIp = "192.168.1.42";
            s.SyncPeerLastPort = 47821;
            s.SyncListenPort = 48000;
            s.SyncPairedKeyProtected = "PROTECTED_B64";
            s.SyncAudioPreferencesEnabled = false;
            s.MarkNightScheduleModified(1766323200000L);
            s.MarkWorkGuardModified(1766323300000L);

            AppSettings clone = s.Clone();
            AssertEqual(s.DeviceId, clone.DeviceId, "Clone preserves DeviceId");
            AssertEqual("Galaxy S24", clone.SyncPeerDeviceName, "Clone preserves peer name");
            AssertEqual(false, clone.SyncAudioPreferencesEnabled, "Clone preserves audio flag");

            string json = AppSettings.SerializeToJson(s);
            AppSettings loaded = AppSettings.DeserializeFromJson(json);
            AssertEqual(s.DeviceId, loaded.DeviceId, "Round-trip DeviceId");
            AssertEqual("192.168.1.42", loaded.SyncPeerLastIp, "Round-trip peer IP");
            AssertEqual(48000, loaded.SyncListenPort, "Round-trip listen port");
            AssertEqual(1766323200000L, AppSettings.ParseIsoUtcToEpochMsOrZero(loaded.NightScheduleUpdatedAtUtc), "Round-trip night updated ms");
            AssertEqual(false, loaded.SyncAudioPreferencesEnabled, "Round-trip audio sync flag");

            loaded.DeviceId = "invalid!";
            loaded.SyncListenPort = 80;
            loaded.SyncPeerLastPort = 99999;
            loaded.DeferredNightScheduleJson = new string('x', 9000);
            loaded.DeferredNightUpdatedAtUtc = "2026-12-21T10:00:00Z";
            loaded.Sanitize();
            AssertEqual(16, loaded.DeviceId.Length, "Invalid DeviceId regenerated");
            AssertEqual(47821, loaded.SyncListenPort, "Invalid listen port reset");
            AssertEqual(47821, loaded.SyncPeerLastPort, "Invalid peer port reset");
            AssertEqual("", loaded.DeferredNightScheduleJson, "Oversized deferred JSON cleared");
            AssertEqual("", loaded.DeferredNightUpdatedAtUtc, "Oversized deferred timestamp cleared");
        }

        private static void TestSettingsLegacyUpgrade()
        {
            string v220Json = "{\"ScheduleEnabled\":true,\"StartHour\":2,\"StartMinute\":15,\"DurationMinutes\":45,"
                + "\"EnabledDays\":[true,true,true,true,true,false,false],\"PreWarningMinutes\":10,\"ReminderMessage\":\"早點睡\","
                + "\"AutoStartEnabled\":false,\"BlockControllerApps\":true,\"ReminderMode\":\"AudioAndNotification\","
                + "\"MusicVolumePercent\":80,\"AutoMuteOnLock\":false,\"SedentaryGuardEnabled\":true,"
                + "\"WorkStartHour\":10,\"WorkStartMinute\":0,\"WorkEndHour\":19,\"WorkEndMinute\":30,"
                + "\"WorkEnabledDays\":[false,true,true,true,true,true,false],\"EyeCareIntervalMinutes\":20,"
                + "\"EyeCareDurationSeconds\":35,\"SedentaryMultiplier\":3,\"SedentaryBreakMinutes\":6}";

            string v230Json = v220Json.TrimEnd('}') + ",\"AutoCheckUpdates\":false,\"LastUpdateCheckUtc\":\"2026-12-21T08:00:00Z\","
                + "\"SkippedUpdateVersion\":\"2.3.1\",\"SnoozedUpdateVersion\":\"\",\"SnoozedUntilUtc\":\"\"}";

            string tempPath = Path.Combine(Path.GetTempPath(), "se_v230_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tempPath, v230Json, Encoding.UTF8);
                AppSettings s230 = AppSettings.LoadOrDefault(tempPath);
                AssertEqual(2, s230.StartHour, "v2.3.0 StartHour preserved");
                AssertEqual(15, s230.StartMinute, "v2.3.0 StartMinute preserved");
                AssertEqual(80, s230.MusicVolumePercent, "v2.3.0 volume preserved");
                AssertEqual(true, s230.SedentaryGuardEnabled, "v2.3.0 sedentary preserved");
                AssertEqual(false, s230.AutoCheckUpdates, "v2.3.0 update pref preserved");
                AssertEqual("2.3.1", s230.SkippedUpdateVersion, "v2.3.0 skipped version preserved");
                AssertEqual(false, s230.SyncPaired, "New sync paired default false");
                AssertEqual(true, s230.SyncNightScheduleEnabled, "New sync night default true");
                AssertEqual(16, s230.DeviceId.Length, "New DeviceId generated");

                AppSettings s220 = AppSettings.DeserializeFromJson(v220Json);
                AssertEqual(45, s220.DurationMinutes, "v2.2.0 duration preserved");
                AssertEqual(true, s220.AutoCheckUpdates, "v2.2.0 gets default AutoCheckUpdates=true");
                AssertEqual(true, s220.SyncActivityResetEnabled, "v2.2.0 gets default SyncActivityResetEnabled=true");
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        private static void TestDpapiProtector()
        {
            DpapiSyncKeyProtector protector = new DpapiSyncKeyProtector();
            byte[] key = SyncCrypto.GenerateRandomBytes(32);
            string wrapped = protector.Protect(key);
            AssertTrue(!string.IsNullOrEmpty(wrapped), "DPAPI output non-empty");
            AssertTrue(!wrapped.Contains(Convert.ToBase64String(key)), "DPAPI output must not contain plaintext key");

            byte[] unwrapped;
            AssertTrue(protector.TryUnprotect(wrapped, out unwrapped), "DPAPI unprotect succeeds");
            AssertTrue(SyncCrypto.ConstantTimeEquals(key, unwrapped), "Unprotected key matches");

            byte[] raw = Convert.FromBase64String(wrapped);
            raw[0] ^= 0xFF;
            byte[] bad;
            AssertEqual(false, protector.TryUnprotect(Convert.ToBase64String(raw), out bad), "Tampered DPAPI rejected");
        }

        private static void TestCryptoEncodings()
        {
            byte[] sample = new byte[] { 0xFB, 0xEF, 0xFE, 0x00, 0x01 };
            string b64u = SyncCrypto.Base64UrlEncode(sample);
            AssertTrue(!b64u.Contains("+") && !b64u.Contains("/") && !b64u.Contains("="), "Base64url has no +/=");
            byte[] decoded;
            AssertTrue(SyncCrypto.TryBase64UrlDecode(b64u, out decoded), "Base64url decodes");
            AssertTrue(SyncCrypto.ConstantTimeEquals(sample, decoded), "Base64url round-trip");

            AssertEqual(false, SyncCrypto.TryBase64UrlDecode("abc=", out decoded), "Padding rejected");
            AssertEqual(false, SyncCrypto.TryBase64UrlDecode("a+b/", out decoded), "Standard b64 rejected");
            AssertEqual(false, SyncCrypto.TryBase64UrlDecode("a", out decoded), "Invalid mod4==1 rejected");

            byte[] buf = new byte[14];
            SyncCrypto.WriteUInt16BE(buf, 0, 0xBEEF);
            SyncCrypto.WriteUInt32BE(buf, 2, 0x12345678u);
            SyncCrypto.WriteInt64BE(buf, 6, 1766323200000L);
            AssertEqual((ushort)0xBEEF, SyncCrypto.ReadUInt16BE(buf, 0), "BE UInt16");
            AssertEqual(0x12345678u, SyncCrypto.ReadUInt32BE(buf, 2), "BE UInt32");
            AssertEqual(1766323200000L, SyncCrypto.ReadInt64BE(buf, 6), "BE Int64");

            string pin = SyncCrypto.GeneratePin6();
            AssertEqual(6, pin.Length, "PIN length 6");
            for (int i = 0; i < 6; i++)
            {
                AssertTrue(pin[i] >= '0' && pin[i] <= '9', "PIN digits only");
            }
        }

        private static void TestFixedCrossPlatformVector()
        {
            byte[] masterKey = new byte[32];
            for (int i = 0; i < 32; i++) masterKey[i] = (byte)i;
            byte[] nonce = new byte[16];
            for (int i = 0; i < 16; i++) nonce[i] = (byte)(0xA0 + i);
            byte[] iv = new byte[16];
            for (int i = 0; i < 16; i++) iv[i] = (byte)(0xB0 + i);

            long tsMs = 1766323200000L;
            ActivityResetPayload payload = new ActivityResetPayload
            {
                DeviceId = "01",
                EventId = "02",
                Reason = "steps",
                OccurredAtMs = tsMs,
                Flags = new SyncCategoryFlags(true, true, true, true)
            };
            string json = SyncProtocol.SerializeActivityReset(payload);
            string expectedJson = "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"steps\",\"occurredAtMs\":1766323200000,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}";
            AssertEqual(expectedJson, json, "§5.6 ActivityReset JSON exact byte match");

            byte[] encKey = SyncCrypto.DeriveEncKey(masterKey);
            byte[] macKey = SyncCrypto.DeriveMacKey(masterKey);
            byte[] encKeySha = SyncCrypto.Sha256(encKey);
            byte[] macKeySha = SyncCrypto.Sha256(macKey);

            byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.ActivityReset, tsMs, nonce, iv, encKey, macKey, json);
            Console.WriteLine("[VECTOR-5.6] encKeySha256=" + SyncCrypto.BytesToHexLower(encKeySha));
            Console.WriteLine("[VECTOR-5.6] macKeySha256=" + SyncCrypto.BytesToHexLower(macKeySha));
            Console.WriteLine("[VECTOR-5.6] ses1FrameLen=" + frame.Length);
            Console.WriteLine("[VECTOR-5.6] ses1FrameHex=" + SyncCrypto.BytesToHexLower(frame));

            SyncReplayCache cache = new SyncReplayCache();
            SyncMsgType outType;
            string outJson;
            long outTs;
            string err;
            AssertTrue(
                SyncCrypto.TryParseAndVerifySes1Packet(frame, encKey, macKey, tsMs, cache, out outType, out outJson, out outTs, out err),
                "Fixed vector decrypts cleanly: " + err);
            AssertEqual(SyncMsgType.ActivityReset, outType, "Vector msgType");
            AssertEqual(expectedJson, outJson, "Vector JSON");
            AssertEqual(tsMs, outTs, "Vector timestamp");
        }

        private static void TestEcdhConversionAndNistGVector()
        {
            // NIST P-256 generator point G (SEC1 uncompressed 65 bytes)
            string gxHex = "6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296";
            string gyHex = "4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5";
            byte[] gx;
            byte[] gy;
            AssertTrue(SyncCrypto.TryHexToBytes(gxHex, out gx) && gx.Length == 32, "Parse G.x");
            AssertTrue(SyncCrypto.TryHexToBytes(gyHex, out gy) && gy.Length == 32, "Parse G.y");

            byte[] gSec1 = new byte[65];
            gSec1[0] = 0x04;
            Buffer.BlockCopy(gx, 0, gSec1, 1, 32);
            Buffer.BlockCopy(gy, 0, gSec1, 33, 32);

            byte[] gCng = SyncCrypto.Sec1ToCngPublicBlob(gSec1);
            AssertEqual(72, gCng.Length, "CNG blob length 72");
            AssertEqual((byte)'E', gCng[0], "ECK1 magic E");
            AssertEqual((byte)'C', gCng[1], "ECK1 magic C");
            AssertEqual((byte)'K', gCng[2], "ECK1 magic K");
            AssertEqual((byte)'1', gCng[3], "ECK1 magic 1");
            AssertEqual((byte)0x20, gCng[4], "cbKey 32 LE");

            byte[] roundTripSec1 = SyncCrypto.CngPublicBlobToSec1(gCng);
            AssertTrue(SyncCrypto.ConstantTimeEquals(gSec1, roundTripSec1), "CNG <-> SEC1 round-trip");

            // Private key d = 1 has public key Q = G; ECDH(d=1, G) => Z = G => Z_x_BE32 = G.x
            byte[] privBlob = new byte[104];
            privBlob[0] = 0x45; privBlob[1] = 0x43; privBlob[2] = 0x4B; privBlob[3] = 0x32; // ECK2
            privBlob[4] = 0x20; privBlob[5] = 0x00; privBlob[6] = 0x00; privBlob[7] = 0x00;
            Buffer.BlockCopy(gx, 0, privBlob, 8, 32);
            Buffer.BlockCopy(gy, 0, privBlob, 40, 32);
            privBlob[103] = 0x01; // d = 1 (32-byte BE)

            byte[] expectedEcdhHash = SyncCrypto.Sha256(gx);
            using (CngKey privKey = CngKey.Import(privBlob, CngKeyBlobFormat.EccPrivateBlob))
            using (ECDiffieHellmanCng ecdh = new ECDiffieHellmanCng(privKey))
            {
                byte[] actualHash = SyncCrypto.DeriveEcdhHash(ecdh, gSec1);
                Console.WriteLine("[VECTOR-ECDH] gCngBlobHex=" + SyncCrypto.BytesToHexLower(gCng));
                Console.WriteLine("[VECTOR-ECDH] sha256GxHex=" + SyncCrypto.BytesToHexLower(actualHash));
                AssertTrue(SyncCrypto.ConstantTimeEquals(expectedEcdhHash, actualHash), "ECDiffieHellmanCng matches exact SHA256(Z_x_BE32)");
            }

            // Two random keypairs derive identical ecdhHash
            using (ECDiffieHellmanCng a = SyncCrypto.CreateP256KeyPair())
            using (ECDiffieHellmanCng b = SyncCrypto.CreateP256KeyPair())
            {
                byte[] pubA = SyncCrypto.ExportPublicKeySec1(a);
                byte[] pubB = SyncCrypto.ExportPublicKeySec1(b);
                byte[] hashAB = SyncCrypto.DeriveEcdhHash(a, pubB);
                byte[] hashBA = SyncCrypto.DeriveEcdhHash(b, pubA);
                AssertTrue(SyncCrypto.ConstantTimeEquals(hashAB, hashBA), "ECDH P-256 symmetry");
            }

            // Invalid off-curve / malformed SEC1 rejected
            bool threw = false;
            try
            {
                byte[] bad = new byte[65];
                bad[0] = 0x04;
                bad[32] = 0x01;
                bad[64] = 0x02;
                using (ECDiffieHellmanCng a = SyncCrypto.CreateP256KeyPair())
                {
                    SyncCrypto.DeriveEcdhHash(a, bad);
                }
            }
            catch
            {
                threw = true;
            }
            AssertTrue(threw, "Off-curve SEC1 point rejected");
        }

        private static void TestSes1SecurityChecks()
        {
            byte[] masterKey = SyncCrypto.GenerateRandomBytes(32);
            byte[] encKey = SyncCrypto.DeriveEncKey(masterKey);
            byte[] macKey = SyncCrypto.DeriveMacKey(masterKey);
            long nowMs = 1766323200000L;
            byte[] nonce = SyncCrypto.GenerateRandomBytes(16);
            byte[] iv = SyncCrypto.GenerateRandomBytes(16);
            byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.Ping, nowMs, nonce, iv, encKey, macKey, "{}");

            SyncReplayCache cache = new SyncReplayCache();
            SyncMsgType mt;
            string json;
            long ts;
            string err;

            // Boundary clock skew +300_000ms allowed
            AssertTrue(SyncCrypto.TryParseAndVerifySes1Packet(frame, encKey, macKey, nowMs + 300000L, cache, out mt, out json, out ts, out err), "Exact +5min allowed");
            // Replay nonce rejected
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(frame, encKey, macKey, nowMs + 300000L, cache, out mt, out json, out ts, out err), "Replay rejected");
            AssertEqual("replay_nonce", err, "Error code replay_nonce");

            // Clock skew +300_001ms rejected
            byte[] frame2 = SyncCrypto.BuildSes1Packet(SyncMsgType.Ping, nowMs, SyncCrypto.GenerateRandomBytes(16), iv, encKey, macKey, "{}");
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(frame2, encKey, macKey, nowMs + 300001L, cache, out mt, out json, out ts, out err), "+5min+1ms rejected");
            AssertEqual("time_skew", err, "Error code time_skew");

            // Tampered MAC rejected
            byte[] badMac = (byte[])frame2.Clone();
            badMac[badMac.Length - 1] ^= 0x01;
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(badMac, encKey, macKey, nowMs, cache, out mt, out json, out ts, out err), "Tampered MAC rejected");
            AssertEqual("bad_mac", err, "Error code bad_mac");

            // Tampered ciphertext rejected BEFORE decryption
            byte[] badCt = (byte[])frame2.Clone();
            badCt[52] ^= 0x01;
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(badCt, encKey, macKey, nowMs, cache, out mt, out json, out ts, out err), "Tampered CT fails MAC first");
            AssertEqual("bad_mac", err, "MAC checked before decrypt");

            // Bad header fields
            byte[] badMagic = (byte[])frame2.Clone();
            badMagic[0] = (byte)'X';
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(badMagic, encKey, macKey, nowMs, cache, out mt, out json, out ts, out err), "Bad magic rejected");

            byte[] badFlags = (byte[])frame2.Clone();
            badFlags[7] = 1;
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(badFlags, encKey, macKey, nowMs, cache, out mt, out json, out ts, out err), "Non-zero flags rejected");

            byte[] badMsgType = (byte[])frame2.Clone();
            badMsgType[5] = 0x7E;
            AssertEqual(false, SyncCrypto.TryParseAndVerifySes1Packet(badMsgType, encKey, macKey, nowMs, cache, out mt, out json, out ts, out err), "Unknown msgType rejected");

            // FIFO eviction and TTL expiry on replay cache
            SyncReplayCache small = new SyncReplayCache(1000L, 2);
            byte[] n1 = new byte[] { 1 };
            byte[] n2 = new byte[] { 2 };
            byte[] n3 = new byte[] { 3 };
            AssertTrue(small.TryAcceptNonce(n1, 100L), "n1 accepted");
            AssertTrue(small.TryAcceptNonce(n2, 200L), "n2 accepted");
            AssertTrue(small.TryAcceptNonce(n3, 300L), "n3 evicts n1");
            AssertEqual(2, small.Count, "Max capacity 2 enforced");
            AssertTrue(small.TryAcceptNonce(n1, 350L), "Evicted n1 re-accepted");
            AssertTrue(small.TryAcceptNonce(n2, 2000L), "TTL expired entries cleared");
        }

        private static void TestUdpPacketSecurity()
        {
            byte[] macKey = SyncCrypto.GenerateRandomBytes(32);
            byte[] nonce = SyncCrypto.GenerateRandomBytes(8);
            byte[] probe = SyncCrypto.BuildUdpPacket(false, 47821, nonce, macKey);
            AssertEqual(28, probe.Length, "UDP probe length 28");

            bool isBeacon;
            ushort port;
            byte[] outNonce;
            AssertTrue(SyncCrypto.TryVerifyUdpPacket(probe, macKey, out isBeacon, out port, out outNonce), "Probe verifies");
            AssertEqual(false, isBeacon, "Is probe");
            AssertEqual((ushort)0, port, "Probe port zeroed");

            byte[] reply = SyncCrypto.BuildUdpPacket(true, 47825, nonce, macKey);
            AssertTrue(SyncCrypto.TryVerifyUdpPacket(reply, macKey, out isBeacon, out port, out outNonce), "Reply verifies");
            AssertEqual(true, isBeacon, "Is beacon reply");
            AssertEqual((ushort)47825, port, "Reply carries actual TCP port");

            reply[20] ^= 0x80;
            AssertEqual(false, SyncCrypto.TryVerifyUdpPacket(reply, macKey, out isBeacon, out port, out outNonce), "Tampered UDP tag rejected");

            byte[] wrongKey = SyncCrypto.GenerateRandomBytes(32);
            AssertEqual(false, SyncCrypto.TryVerifyUdpPacket(probe, wrongKey, out isBeacon, out port, out outNonce), "Wrong key UDP rejected");
        }

        private static void TestProtocolRoundTrips()
        {
            byte[] sei = SyncProtocol.BuildSei1Packet(SyncSeiType.PairInitReq, "{\"v\":1}");
            SyncSeiType st;
            int plen;
            AssertTrue(SyncProtocol.TryParseSei1Header(SubArray(sei, 0, 10), out st, out plen), "SEI1 header valid");
            AssertEqual(SyncSeiType.PairInitReq, st, "SEI1 type");
            AssertEqual(7, plen, "SEI1 payload length");

            byte[] badSei = (byte[])sei.Clone();
            SyncCrypto.WriteUInt32BE(badSei, 6, 4097u);
            AssertEqual(false, SyncProtocol.TryParseSei1Header(SubArray(badSei, 0, 10), out st, out plen), "SEI1 > 4096 rejected");

            byte[] pub = new byte[65]; pub[0] = 0x04; pub[1] = 0x11; pub[64] = 0x22;
            byte[] nonce = SyncCrypto.GenerateRandomBytes(16);
            PairInitReqPayload pir = new PairInitReqPayload { Version = 1, Mode = "qr", SessionId = "0123456789abcdef", ClientPubSec1 = pub, ClientNonce = nonce };
            PairInitReqPayload pirOut;
            AssertTrue(SyncProtocol.TryDeserializePairInitReq(SyncProtocol.SerializePairInitReq(pir), out pirOut), "PairInitReq round-trip");
            AssertEqual("qr", pirOut.Mode, "PairInitReq mode");

            StateExchangePayload state = new StateExchangePayload
            {
                DeviceId = "abcd0123",
                DeviceName = "PC \"Test\"\nLine",
                SentAtMs = 1766323200000L,
                Flags = new SyncCategoryFlags(true, false, true, true),
                ActiveScheduledLockEndMs = 0,
                NightSchedule = new NightScheduleSyncData
                {
                    UpdatedAtMs = 1000L,
                    SourceDeviceId = "abcd0123",
                    ScheduleEnabled = true,
                    StartHour = 1,
                    StartMinute = 0,
                    DurationMinutes = 60,
                    EnabledDaysMask = 127,
                    PreWarningMinutes = 5,
                    ReminderMessage = "該去睡覺了"
                },
                AudioPrefs = new AudioPrefsSyncData
                {
                    UpdatedAtMs = 2000L,
                    SourceDeviceId = "abcd0123",
                    ReminderMode = "AudioAndNotification",
                    MusicVolumePercent = 70,
                    AutoMuteOnLock = false
                },
                WorkGuard = new WorkGuardSyncData
                {
                    UpdatedAtMs = 3000L,
                    SourceDeviceId = "abcd0123",
                    Enabled = true,
                    WorkStartHour = 9,
                    WorkStartMinute = 0,
                    WorkEndHour = 18,
                    WorkEndMinute = 0,
                    WorkDaysMask = 62,
                    EyeIntervalMinutes = 25,
                    EyeDurationSeconds = 40,
                    SedentaryMultiplier = 2,
                    SedentaryBreakMinutes = 5
                }
            };
            StateExchangePayload stateOut;
            AssertTrue(SyncProtocol.TryDeserializeStateExchange(SyncProtocol.SerializeStateExchange(state), out stateOut), "StateExchange round-trip");
            AssertEqual("該去睡覺了", stateOut.NightSchedule.ReminderMessage, "Chinese message preserved");
            AssertEqual("AudioAndNotification", stateOut.AudioPrefs.ReminderMode, "ReminderMode preserved");
            AssertEqual(62, stateOut.WorkGuard.WorkDaysMask, "WorkDaysMask preserved");
            AssertEqual(false, stateOut.Flags.Audio, "Flags preserved");

            SyncAckPayload ack = new SyncAckPayload { DeviceId = "d1", AcceptedCategories = new List<string> { "night", "work" }, RejectedNightLockActive = true, ActiveScheduledLockEndMs = 1766340000000L };
            SyncAckPayload ackOut;
            AssertTrue(SyncProtocol.TryDeserializeSyncAck(SyncProtocol.SerializeSyncAck(ack), out ackOut), "SyncAck round-trip");
            AssertEqual(2, ackOut.AcceptedCategories.Count, "Ack categories count");
            AssertEqual(true, ackOut.RejectedNightLockActive, "Ack rejected flag");

            LockAlignPayload align = new LockAlignPayload { DeviceId = "d1", ActiveScheduledLockEndMs = 1766340000000L, ReminderMessage = "晚安", WindowRange = "01:00 – 02:00", Flags = new SyncCategoryFlags() };
            LockAlignPayload alignOut;
            AssertTrue(SyncProtocol.TryDeserializeLockAlign(SyncProtocol.SerializeLockAlign(align), out alignOut), "LockAlign round-trip");
            AssertEqual("晚安", alignOut.ReminderMessage, "LockAlign message");

            UnpairPayload unpOut;
            AssertTrue(SyncProtocol.TryDeserializeUnpair(SyncProtocol.SerializeUnpair(new UnpairPayload { DeviceId = "d1", Reason = "user_unpair" }), out unpOut), "Unpair round-trip");

            ErrorPayload errOut;
            AssertTrue(SyncProtocol.TryDeserializeError(SyncProtocol.SerializeError(new ErrorPayload { Code = "time_skew", Message = "bad" }), out errOut), "Error round-trip");
        }

        private static void TestProtocolStrictJsonRejection()
        {
            // Nesting depth > 16 rejected
            string deep = new string('[', 18) + new string(']', 18);
            AssertEqual(false, SyncProtocol.ValidateJsonStructure(deep), "Depth 18 rejected");

            // Trailing garbage rejected
            AssertEqual(false, SyncProtocol.ValidateJsonStructure("{} garbage"), "Trailing garbage rejected");

            // Duplicate key rejected
            AssertEqual(false, SyncProtocol.ValidateJsonStructure("{\"a\":1,\"a\":2}"), "Duplicate key rejected");

            // Lone surrogate rejected
            AssertEqual(false, SyncProtocol.ValidateJsonStructure("{\"a\":\"\\uD800\"}"), "Lone surrogate rejected");

            // Unescaped control char rejected
            AssertEqual(false, SyncProtocol.ValidateJsonStructure("{\"a\":\"line\nbreak\"}"), "Unescaped newline rejected");

            // Invalid ActivityReset reason rejected
            ActivityResetPayload badAct;
            AssertEqual(false, SyncProtocol.TryDeserializeActivityReset(
                "{\"deviceId\":\"01\",\"eventId\":\"02\",\"reason\":\"teleport\",\"occurredAtMs\":1766323200000,\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}}",
                out badAct), "Invalid activity reason rejected");
        }

        private static void TestQrPayloadValidation()
        {
            byte[] key = SyncCrypto.GenerateRandomBytes(32);
            SyncQrPayload qr = new SyncQrPayload("192.168.1.10", 47821, "a1b2c3d4e5f60708", key, 1766323500L);
            string uri = qr.ToUri();
            AssertTrue(uri.StartsWith("SE1|192.168.1.10|47821|a1b2c3d4e5f60708|", StringComparison.Ordinal), "URI format");

            SyncQrPayload parsed;
            AssertTrue(SyncQrPayload.TryParseUri(uri, false, out parsed), "Valid RFC1918 QR URI parses");
            AssertTrue(SyncCrypto.ConstantTimeEquals(key, parsed.TempPairKey), "TempPairKey matches");

            // Reject public IP
            SyncQrPayload pubQr = new SyncQrPayload("8.8.8.8", 47821, "a1b2c3d4e5f60708", key, 1766323500L);
            AssertEqual(false, SyncQrPayload.TryParseUri(pubQr.ToUri(), false, out parsed), "Public IP QR rejected");

            // Loopback allowed only when test flag true
            SyncQrPayload loopQr = new SyncQrPayload("127.0.0.1", 47821, "a1b2c3d4e5f60708", key, 1766323500L);
            AssertEqual(false, SyncQrPayload.TryParseUri(loopQr.ToUri(), false, out parsed), "Loopback rejected in prod");
            AssertTrue(SyncQrPayload.TryParseUri(loopQr.ToUri(), true, out parsed), "Loopback allowed in test");

            AssertEqual(false, SyncQrPayload.TryParseUri("SE2|192.168.1.10|47821|a1b2c3d4e5f60708|" + SyncCrypto.Base64UrlEncode(key) + "|1766323500", false, out parsed), "Bad prefix rejected");
            AssertEqual(false, SyncQrPayload.TryParseUri("SE1|192.168.1.10|80|a1b2c3d4e5f60708|" + SyncCrypto.Base64UrlEncode(key) + "|1766323500", false, out parsed), "Low port rejected");
        }

        private static void TestRfc1918Checks()
        {
            AssertTrue(SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("10.0.0.1")), "10.0.0.1");
            AssertTrue(SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("172.16.0.1")), "172.16.0.1");
            AssertTrue(SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("172.31.255.254")), "172.31.255.254");
            AssertTrue(SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("192.168.0.100")), "192.168.0.100");
            AssertTrue(SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("::ffff:192.168.1.5")), "IPv4-mapped RFC1918");

            AssertEqual(false, SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("172.15.255.255")), "172.15 rejected");
            AssertEqual(false, SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("172.32.0.1")), "172.32 rejected");
            AssertEqual(false, SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("169.254.1.1")), "Link-local rejected");
            AssertEqual(false, SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("8.8.8.8")), "Public rejected");
            AssertEqual(false, SyncPlatformHelper.IsRfc1918Ipv4(IPAddress.Parse("127.0.0.1")), "Loopback not RFC1918");
            AssertTrue(SyncPlatformHelper.IsAllowedPeerAddress(IPAddress.Parse("127.0.0.1"), true), "Loopback allowed with test flag");
        }

        private static void TestConflictIntersectionAndLww()
        {
            AppSettings local = new AppSettings();
            local.SyncPaired = true;
            local.DeviceId = "1111111111111111";
            local.SyncNightScheduleEnabled = true;
            local.SyncAudioPreferencesEnabled = false; // unchecked locally!
            local.SyncWorkGuardEnabled = true;
            local.MusicVolumePercent = 35;
            local.StartHour = 1;
            local.StartMinute = 30;
            local.MarkNightScheduleModified(1000L);
            local.MarkAudioPrefsModified(1000L);
            local.MarkWorkGuardModified(2000L);

            StateExchangePayload remote = new StateExchangePayload
            {
                DeviceId = "2222222222222222",
                DeviceName = "Phone",
                SentAtMs = 5000L,
                Flags = new SyncCategoryFlags(true, true, false, true), // work unchecked remotely!
                NightSchedule = new NightScheduleSyncData { UpdatedAtMs = 5000L, SourceDeviceId = "2222222222222222", ScheduleEnabled = true, StartHour = 0, StartMinute = 45, DurationMinutes = 90, EnabledDaysMask = 127, PreWarningMinutes = 10, ReminderMessage = "早睡" },
                AudioPrefs = new AudioPrefsSyncData { UpdatedAtMs = 9000L, SourceDeviceId = "2222222222222222", ReminderMode = "NotificationOnly", MusicVolumePercent = 95, AutoMuteOnLock = false },
                WorkGuard = new WorkGuardSyncData { UpdatedAtMs = 9000L, SourceDeviceId = "2222222222222222", Enabled = true, EyeIntervalMinutes = 15, EyeDurationSeconds = 20, SedentaryMultiplier = 4, SedentaryBreakMinutes = 10 }
            };

            SyncMergeResult res = SyncConflictResolver.ApplyRemoteState(local, remote, 5000L, 0L, true, TimeZoneInfo.Utc);
            AssertEqual(0, local.StartHour, "Night synced");
            AssertEqual(45, local.StartMinute, "Night minute synced");
            AssertEqual(35, local.MusicVolumePercent, "Audio NOT overwritten (local unchecked)");
            AssertEqual(25, local.EyeCareIntervalMinutes, "Work NOT overwritten (remote unchecked)");
            AssertEqual(1, res.AcceptedCategories.Count, "Only night accepted");
            AssertEqual("night", res.AcceptedCategories[0], "Accepted night");

            // Tie-break when updatedAtMs equal -> greater sourceDeviceId wins
            AssertTrue(SyncConflictResolver.ShouldRemoteWinLww(5000L, "bbbb", 5000L, "aaaa", true), "Higher deviceId wins tie");
            AssertEqual(false, SyncConflictResolver.ShouldRemoteWinLww(5000L, "aaaa", 5000L, "bbbb", true), "Lower deviceId loses tie");
            // Both 0 -> Windows host wins
            AssertEqual(false, SyncConflictResolver.ShouldRemoteWinLww(0L, "z", 0L, "a", true), "Local Windows wins 0/0");
            AssertTrue(SyncConflictResolver.ShouldRemoteWinLww(0L, "a", 0L, "z", false), "Remote Windows wins 0/0");
        }

        private static void TestConflictNightAntiRegretAndAlign()
        {
            // Active lock window: 01:00 - 02:00 UTC on 2026-12-22; now = 01:15 UTC
            DateTime nowUtc = new DateTime(2026, 12, 22, 1, 15, 0, DateTimeKind.Utc);
            DateTime lockEndUtc = new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);
            long nowMs = SyncPlatformHelper.ToEpochMs(nowUtc);
            long lockEndMs = SyncPlatformHelper.ToEpochMs(lockEndUtc);

            AppSettings local = new AppSettings();
            local.SyncPaired = true;
            local.DeviceId = "1111111111111111";
            local.ScheduleEnabled = true;
            local.StartHour = 1;
            local.StartMinute = 0;
            local.DurationMinutes = 60;
            local.MarkNightScheduleModified(nowMs - 10000L);

            // Attempt 1: disable schedule during active lock -> REJECTED + deferred + LockAlign returned
            StateExchangePayload downgrade = new StateExchangePayload
            {
                DeviceId = "2222222222222222",
                SentAtMs = nowMs,
                Flags = new SyncCategoryFlags(true, true, true, true),
                NightSchedule = new NightScheduleSyncData { UpdatedAtMs = nowMs + 1000L, SourceDeviceId = "2222222222222222", ScheduleEnabled = false, StartHour = 2, StartMinute = 0, DurationMinutes = 30, EnabledDaysMask = 127, PreWarningMinutes = 5, ReminderMessage = "改晚" }
            };
            SyncMergeResult res = SyncConflictResolver.ApplyRemoteState(local, downgrade, nowMs, lockEndMs, true, TimeZoneInfo.Utc);
            AssertEqual(true, res.RejectedNightLockActive, "Downgrade rejected during active lock");
            AssertEqual(lockEndMs, res.NightLockAlignEndMsToSend, "Returns LockAlign end");
            AssertEqual(true, local.ScheduleEnabled, "Schedule remains enabled");
            AssertEqual(1, local.StartHour, "StartHour unchanged");
            AssertTrue(!string.IsNullOrEmpty(local.DeferredNightScheduleJson), "Downgrade deferred");

            // While still locked, deferred schedule must NOT apply
            AssertEqual(false, SyncConflictResolver.ApplyDeferredNightScheduleIfReady(local, lockEndMs - 1000L, lockEndMs), "Deferred stays held during lock");
            // After lock naturally ends, deferred applies cleanly!
            AssertEqual(true, SyncConflictResolver.ApplyDeferredNightScheduleIfReady(local, lockEndMs + 1000L, 0L), "Deferred applies after lock ends");
            AssertEqual(false, local.ScheduleEnabled, "Deferred change now active");
            AssertEqual(2, local.StartHour, "Deferred StartHour now active");
            AssertEqual("", local.DeferredNightScheduleJson, "Deferred cleared");

            // LockAlign checks: never shortens, rejects > 8h
            local.ScheduleEnabled = true;
            LockAlignPayload alignShort = new LockAlignPayload { DeviceId = "2222222222222222", ActiveScheduledLockEndMs = nowMs + 10000L, Flags = new SyncCategoryFlags() };
            AssertEqual(lockEndMs, SyncConflictResolver.ApplyIncomingLockAlign(local, alignShort, nowMs, lockEndMs), "Never shortens existing lock");

            LockAlignPayload alignExtend = new LockAlignPayload { DeviceId = "2222222222222222", ActiveScheduledLockEndMs = lockEndMs + 1800000L, Flags = new SyncCategoryFlags() };
            AssertEqual(lockEndMs + 1800000L, SyncConflictResolver.ApplyIncomingLockAlign(local, alignExtend, nowMs, lockEndMs), "Extends to later end");

            LockAlignPayload alignTooLong = new LockAlignPayload { DeviceId = "2222222222222222", ActiveScheduledLockEndMs = nowMs + SyncConstants.MaxLockAlignMs + 60000L, Flags = new SyncCategoryFlags() };
            AssertEqual(0L, SyncConflictResolver.ApplyIncomingLockAlign(local, alignTooLong, nowMs, 0L), "Rejects > 8h LockAlign");
        }

        private static void TestConflictActivityResetValidation()
        {
            long nowMs = 1766323200000L;
            AppSettings local = new AppSettings();
            local.SyncPaired = true;
            local.SyncPeerDeviceId = "peer1234";
            local.SyncActivityResetEnabled = true;

            ActivityResetPayload ok = new ActivityResetPayload { DeviceId = "peer1234", EventId = "ev1", Reason = "steps", OccurredAtMs = nowMs, Flags = new SyncCategoryFlags() };
            AssertTrue(SyncConflictResolver.ShouldAcceptRemoteActivityReset(local, ok, nowMs), "Valid reset accepted");

            ok.DeviceId = "stranger";
            AssertEqual(false, SyncConflictResolver.ShouldAcceptRemoteActivityReset(local, ok, nowMs), "Wrong device rejected");

            ok.DeviceId = "peer1234";
            ok.Flags.Activity = false;
            AssertEqual(false, SyncConflictResolver.ShouldAcceptRemoteActivityReset(local, ok, nowMs), "Remote unchecked rejected");

            ok.Flags.Activity = true;
            ok.OccurredAtMs = nowMs - 400000L;
            AssertEqual(false, SyncConflictResolver.ShouldAcceptRemoteActivityReset(local, ok, nowMs), "Stale event rejected");
        }

        private static void TestEndToEndQrPairingAndSync()
        {
            AppSettings hostSettings = new AppSettings();
            hostSettings.DeviceName = "TestHostPC";
            hostSettings.StartHour = 1;
            hostSettings.StartMinute = 30;
            hostSettings.MarkNightScheduleModified(1000L);

            DateTime fixedNow = DateTime.UtcNow;
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);
            ManualResetEvent pairedEv = new ManualResetEvent(false);
            ManualResetEvent settingsAppliedEv = new ManualResetEvent(false);
            ManualResetEvent activityEv = new ManualResetEvent(false);
            string receivedReason = "";
            int activityCount = 0;

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings,
                new FakeKeyProtector(),
                delegate { return fixedNow; },
                delegate { return 0L; },
                TimeZoneInfo.Utc,
                0,
                0,
                false,
                true,
                true))
            {
                coord.PairingCompleted += delegate { pairedEv.Set(); };
                coord.RemoteSettingsApplied += delegate(AppSettings updated, SyncMergeResult merge)
                {
                    if (updated.StartHour == 0 && updated.StartMinute == 45) settingsAppliedEv.Set();
                };
                coord.RemoteActivityResetReceived += delegate(string reason, long occurredAt)
                {
                    receivedReason = reason;
                    Interlocked.Increment(ref activityCount);
                    activityEv.Set();
                };
                coord.Start();

                PairingSessionInfo session = coord.StartPairingSession();
                SyncQrPayload qr;
                AssertTrue(SyncQrPayload.TryParseUri(session.QrUri, true, out qr), "QR URI parses in loopback mode");

                SyncPairingClientResult pairRes = SyncCoordinator.RunPairingClient(
                    qr.Ip, qr.Port, "qr", qr.SessionIdHex, qr.TempPairKey,
                    "9f8e7d6c5b4a3210", "Galaxy S24", "android",
                    new SyncCategoryFlags(true, true, true, true), nowMs, true);
                AssertTrue(pairRes.Success, "QR pairing succeeds: " + pairRes.ErrorCode);
                AssertTrue(pairRes.InitialState != null, "Initial StateExchange received");
                AssertTrue(pairedEv.WaitOne(2000), "PairingCompleted fired");

                byte[] encKey = SyncCrypto.DeriveEncKey(pairRes.MasterKey);
                byte[] macKey = SyncCrypto.DeriveMacKey(pairRes.MasterKey);

                using (TcpClient client = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 3000;
                    StateExchangePayload delta = new StateExchangePayload
                    {
                        DeviceId = "9f8e7d6c5b4a3210",
                        DeviceName = "Galaxy S24",
                        SentAtMs = nowMs,
                        Flags = new SyncCategoryFlags(true, true, true, true),
                        NightSchedule = new NightScheduleSyncData { UpdatedAtMs = nowMs, SourceDeviceId = "9f8e7d6c5b4a3210", ScheduleEnabled = true, StartHour = 0, StartMinute = 45, DurationMinutes = 60, EnabledDaysMask = 127, PreWarningMinutes = 5, ReminderMessage = "早睡" }
                    };
                    byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.SyncDelta, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(delta));
                    stream.Write(frame, 0, frame.Length);
                    stream.Flush();

                    SyncMsgType replyType;
                    string replyJson;
                    AssertTrue(ReadNextSes1(stream, encKey, macKey, nowMs, out replyType, out replyJson), "Read single StateExchange reply");
                    AssertEqual(SyncMsgType.StateExchange, replyType, "Expected single StateExchange reply (no leading SyncAck)");
                    StateExchangePayload replyState;
                    AssertTrue(SyncProtocol.TryDeserializeStateExchange(replyJson, out replyState), "Parse StateExchange reply");
                    AssertEqual(false, replyState.RejectedNightLockActive, "Not rejected");
                    AssertEqual(0, replyState.NightSchedule.StartHour, "Reply carries merged StartHour 0");
                    AssertEqual(45, replyState.NightSchedule.StartMinute, "Reply carries merged StartMinute 45");
                    AssertTrue(settingsAppliedEv.WaitOne(2000), "RemoteSettingsApplied fired");

                    // Send ActivityReset twice with same eventId -> deduped to 1 callback!
                    ActivityResetPayload act = new ActivityResetPayload { DeviceId = "9f8e7d6c5b4a3210", EventId = "dup00001", Reason = "steps", OccurredAtMs = nowMs, Flags = new SyncCategoryFlags() };
                    string actJson = SyncProtocol.SerializeActivityReset(act);
                    byte[] f1 = SyncCrypto.BuildSes1Packet(SyncMsgType.ActivityReset, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, actJson);
                    byte[] f2 = SyncCrypto.BuildSes1Packet(SyncMsgType.ActivityReset, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, actJson);
                    stream.Write(f1, 0, f1.Length);
                    stream.Write(f2, 0, f2.Length);
                    stream.Flush();
                    AssertTrue(activityEv.WaitOne(2000), "ActivityReset received");
                    Thread.Sleep(150);
                    AssertEqual("steps", receivedReason, "Activity reason steps");
                    AssertEqual(1, activityCount, "Duplicate eventId deduplicated");

                    // Host pushes NotifyLocalActivityReset straight down active socket
                    AssertTrue(coord.NotifyLocalActivityReset("pc_idle"), "Host pushed pc_idle");
                    AssertTrue(ReadNextSes1(stream, encKey, macKey, nowMs, out replyType, out replyJson), "Client received pushed ActivityReset");
                    AssertEqual(SyncMsgType.ActivityReset, replyType, "Pushed msgType ActivityReset");
                }
            }
        }

        private static void TestPinPairingAndFiveFailureLockout()
        {
            AppSettings hostSettings = new AppSettings();
            DateTime fixedNow = DateTime.UtcNow;
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, new FakeKeyProtector(), delegate { return fixedNow; }, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, false, true, true))
            {
                coord.Start();
                PairingSessionInfo session = coord.StartPairingSession();
                string wrongPin = session.Pin6 == "000000" ? "111111" : "000000";

                for (int i = 1; i <= 5; i++)
                {
                    SyncPairingClientResult bad = SyncCoordinator.RunPairingClient(
                        "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(wrongPin),
                        "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                    AssertEqual(false, bad.Success, "Wrong PIN attempt " + i + " fails");
                }

                AssertTrue(coord.GetActivePairingSession() == null, "Session destroyed after 5 failures");
                SyncPairingClientResult afterLock = SyncCoordinator.RunPairingClient(
                    "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(session.Pin6),
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                AssertEqual(false, afterLock.Success, "Correct PIN rejected after lockout");

                // Start fresh session and succeed with correct PIN
                PairingSessionInfo session2 = coord.StartPairingSession();
                SyncPairingClientResult ok = SyncCoordinator.RunPairingClient(
                    "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(session2.Pin6),
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                AssertTrue(ok.Success, "Valid PIN pairing succeeds: " + ok.ErrorCode);
            }
        }

        private static void TestLoopbackNightLockRejection()
        {
            DateTime fixedNow = new DateTime(2026, 12, 22, 1, 15, 0, DateTimeKind.Utc);
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);
            long lockEndMs = SyncPlatformHelper.ToEpochMs(new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc));
            AppSettings hostSettings = new AppSettings();
            hostSettings.ScheduleEnabled = true;
            hostSettings.StartHour = 1;
            hostSettings.StartMinute = 0;
            hostSettings.DurationMinutes = 60;

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, new FakeKeyProtector(), delegate { return fixedNow; }, delegate { return lockEndMs; },
                TimeZoneInfo.Utc, 0, 0, false, true, true))
            {
                coord.Start();
                PairingSessionInfo session = coord.StartPairingSession();
                SyncQrPayload qr;
                AssertTrue(SyncQrPayload.TryParseUri(session.QrUri, true, out qr), "QR parse");
                SyncPairingClientResult pairRes = SyncCoordinator.RunPairingClient(
                    qr.Ip, qr.Port, "qr", qr.SessionIdHex, qr.TempPairKey,
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                AssertTrue(pairRes.Success, "Paired");

                byte[] encKey = SyncCrypto.DeriveEncKey(pairRes.MasterKey);
                byte[] macKey = SyncCrypto.DeriveMacKey(pairRes.MasterKey);
                using (TcpClient client = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 3000;
                    StateExchangePayload downgrade = new StateExchangePayload
                    {
                        DeviceId = "9f8e7d6c5b4a3210",
                        SentAtMs = nowMs,
                        Flags = new SyncCategoryFlags(true, true, true, true),
                        NightSchedule = new NightScheduleSyncData { UpdatedAtMs = nowMs + 1000L, SourceDeviceId = "9f8e7d6c5b4a3210", ScheduleEnabled = false, StartHour = 3, StartMinute = 0, DurationMinutes = 30, EnabledDaysMask = 127, PreWarningMinutes = 5, ReminderMessage = "skip" }
                    };
                    byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.SyncDelta, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(downgrade));
                    stream.Write(frame, 0, frame.Length);
                    stream.Flush();

                    SyncMsgType t1;
                    string j1;
                    AssertTrue(ReadNextSes1(stream, encKey, macKey, nowMs, out t1, out j1), "Read single StateExchange reply");
                    AssertEqual(SyncMsgType.StateExchange, t1, "Single reply must be StateExchange (no leading SyncAck)");
                    StateExchangePayload reply;
                    AssertTrue(SyncProtocol.TryDeserializeStateExchange(j1, out reply), "Parse StateExchange reply");
                    AssertEqual(true, reply.RejectedNightLockActive, "Downgrade rejected flagged in StateExchange");
                    AssertEqual(lockEndMs, reply.ActiveScheduledLockEndMs, "StateExchange carries host lockEndMs");
                    AssertEqual(true, reply.NightSchedule.ScheduleEnabled, "Host schedule stays enabled");
                    AssertEqual(1, reply.NightSchedule.StartHour, "Host StartHour stays 1");

                    // Ensure NO trailing extra SyncAck or LockAlign frame was sent.
                    stream.ReadTimeout = 150;
                    SyncMsgType extraType;
                    string extraJson;
                    AssertEqual(false, ReadNextSes1(stream, encKey, macKey, nowMs, out extraType, out extraJson), "No extra frame after single StateExchange");
                }
            }
        }

        private static void TestReconnectUnpairAndTimeSkew()
        {
            DateTime fixedNow = DateTime.UtcNow;
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);
            AppSettings hostSettings = new AppSettings();
            ManualResetEvent unpairedEv = new ManualResetEvent(false);

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, new FakeKeyProtector(), delegate { return fixedNow; }, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, false, true, true))
            {
                coord.RemoteUnpaired += delegate { unpairedEv.Set(); };
                coord.Start();
                PairingSessionInfo s = coord.StartPairingSession();
                SyncPairingClientResult pairRes = SyncCoordinator.RunPairingClient(
                    "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(s.Pin6),
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                AssertTrue(pairRes.Success, "Paired");

                byte[] encKey = SyncCrypto.DeriveEncKey(pairRes.MasterKey);
                byte[] macKey = SyncCrypto.DeriveMacKey(pairRes.MasterKey);

                // Time skew > 5 min triggers explicit time-skew status
                using (TcpClient skewClient = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream stream = skewClient.GetStream())
                {
                    byte[] skewed = SyncCrypto.BuildSes1Packet(SyncMsgType.Ping, nowMs - 400000L, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, "{}");
                    stream.Write(skewed, 0, skewed.Length);
                    stream.Flush();
                    Thread.Sleep(150);
                }
                AssertEqual(true, coord.GetStatusSnapshot().IsTimeSkewError, "Time skew flagged");
                AssertEqual(SyncConstants.TimeSkewErrorMessage, coord.GetStatusSnapshot().LastErrorMessage, "Time skew localized msg");

                // Reconnect with StateExchange -> receives SINGLE StateExchange reply (no leading SyncAck, no echo loop)
                using (TcpClient client = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 3000;
                    StateExchangePayload st = SyncConflictResolver.BuildStateExchangePayload(new AppSettings { DeviceId = "9f8e7d6c5b4a3210" }, nowMs, 0L);
                    byte[] stFrame = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(st));
                    stream.Write(stFrame, 0, stFrame.Length);
                    stream.Flush();

                    SyncMsgType t1;
                    string j1;
                    AssertTrue(ReadNextSes1(stream, encKey, macKey, nowMs, out t1, out j1), "Read single host StateExchange");
                    AssertEqual(SyncMsgType.StateExchange, t1, "Single reply must be StateExchange");
                    stream.ReadTimeout = 150;
                    SyncMsgType extraType;
                    string extraJson;
                    AssertEqual(false, ReadNextSes1(stream, encKey, macKey, nowMs, out extraType, out extraJson), "No extra frame after single StateExchange");
                    stream.ReadTimeout = 3000;

                    // Send Unpair
                    byte[] unpFrame = SyncCrypto.BuildSes1Packet(SyncMsgType.Unpair, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeUnpair(new UnpairPayload { DeviceId = "9f8e7d6c5b4a3210", Reason = "user_unpair" }));
                    stream.Write(unpFrame, 0, unpFrame.Length);
                    stream.Flush();
                    AssertTrue(unpairedEv.WaitOne(2000), "RemoteUnpaired fired");
                    AssertEqual(false, coord.GetStatusSnapshot().IsPaired, "Coordinator now unpaired");
                }
            }
        }

        private static void TestLoopbackUdpDiscovery()
        {
            DateTime fixedNow = DateTime.UtcNow;
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);
            byte[] masterKey = SyncCrypto.GenerateRandomBytes(32);
            FakeKeyProtector prot = new FakeKeyProtector();
            AppSettings hostSettings = new AppSettings();
            hostSettings.SyncPaired = true;
            hostSettings.SyncPeerDeviceId = "peer";
            hostSettings.SyncPairedKeyProtected = prot.Protect(masterKey);

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, prot, delegate { return fixedNow; }, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, true, true, true))
            {
                coord.Start();
                AssertTrue(coord.UdpListenPort > 0 && coord.TcpListenPort > 0, "Both TCP & UDP bound");
                byte[] macKey = SyncCrypto.DeriveMacKey(masterKey);

                IPAddress respIp;
                int respPort;
                AssertTrue(
                    LanSyncTransport.SendUdpProbeAndWaitReply(IPAddress.Loopback, coord.UdpListenPort, macKey, 2000, true, out respIp, out respPort),
                    "UDP SEP1 probe got SEB1 reply");
                AssertEqual(coord.TcpListenPort, respPort, "Reply returned actual TCP port");

                // Wrong MAC key receives no reply
                byte[] wrongMac = SyncCrypto.DeriveMacKey(SyncCrypto.GenerateRandomBytes(32));
                AssertEqual(
                    false,
                    LanSyncTransport.SendUdpProbeAndWaitReply(IPAddress.Loopback, coord.UdpListenPort, wrongMac, 350, true, out respIp, out respPort),
                    "Wrong MAC key ignored");
                AssertTrue(nowMs > 0L, "Keep timestamp used");
            }
        }

        private static void TestDisallowLoopbackInProdMode()
        {
            DateTime fixedNow = DateTime.UtcNow;
            using (SyncCoordinator coord = new SyncCoordinator(
                new AppSettings(), new FakeKeyProtector(), delegate { return fixedNow; }, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, false, false, true))
            {
                coord.Start();
                PairingSessionInfo s = coord.StartPairingSession();
                using (TcpClient client = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 1000;
                    byte[] pub = new byte[65]; pub[0] = 0x04;
                    byte[] sei = SyncProtocol.BuildSei1Packet(SyncSeiType.PairInitReq, SyncProtocol.SerializePairInitReq(new PairInitReqPayload
                    {
                        Version = 1,
                        Mode = "pin",
                        SessionId = "",
                        ClientPubSec1 = pub,
                        ClientNonce = SyncCrypto.GenerateRandomBytes(16)
                    }));
                    try { stream.Write(sei, 0, sei.Length); stream.Flush(); } catch { }
                    byte[] buf = new byte[1];
                    int n = 0;
                    try { n = stream.Read(buf, 0, 1); } catch { }
                    AssertEqual(0, n, "Loopback rejected when allowLoopbackForTest=false");
                }
                AssertTrue(!string.IsNullOrEmpty(s.Pin6), "Session active");
            }
        }

        private static void TestQrCodeEncoderFull()
        {
            // Known format/version BCH vectors from ISO/IEC 18004
            AssertEqual(0x5412, QrCodeEncoder.ComputeFormatBits(0), "Format bits EC-M mask 0 == 0x5412");
            AssertEqual(0x07C94, QrCodeEncoder.ComputeVersionBits(7), "Version 7 bits == 0x07C94");

            // RS syndrome check across random data lengths
            byte[] sampleData = new byte[] { 0x40, 0xD2, 0x75, 0x47, 0x76, 0x17, 0x32, 0x06, 0x27, 0x26, 0x96, 0xC6, 0xC6, 0x96, 0x70, 0xEC };
            byte[] ec = QrCodeEncoder.ComputeReedSolomonRemainder(sampleData, 10);
            AssertTrue(QrCodeEncoder.VerifyReedSolomonBlock(sampleData, ec), "RS syndrome == 0 for V1-M block");

            // Capacities V1..V10 EC-M
            int[] maxCaps = new int[] { 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 };
            for (int v = 1; v <= 10; v++)
            {
                string payload = new string('A', maxCaps[v - 1]);
                QrMatrix m = QrCodeEncoder.Encode(payload);
                AssertEqual(v, m.Version, "Exact version selected for cap " + maxCaps[v - 1]);
                AssertEqual(17 + v * 4, m.Size, "Matrix size matches version");
                AssertTrue(m.GetModule(m.Size - 8, 8), "Dark module set for V" + v);
                AssertTrue(m.GetModule(0, 0) && m.GetModule(3, 3) && !m.GetModule(1, 1), "Top-left finder OK for V" + v);
                AssertTrue(m.GetModule(0, m.Size - 1) && m.GetModule(3, m.Size - 4), "Top-right finder OK for V" + v);
                AssertTrue(m.GetModule(m.Size - 1, 0) && m.GetModule(m.Size - 4, 3), "Bottom-left finder OK for V" + v);
            }

            bool overflowThrew = false;
            try { QrCodeEncoder.Encode(new string('A', 214)); } catch { overflowThrew = true; }
            AssertTrue(overflowThrew, "214 bytes exceeds V10-M capacity");

            // Real SE1 URI fits in Version 6-M (41x41)
            string realUri = "SE1|192.168.100.100|47821|a1b2c3d4e5f60708|" + SyncCrypto.Base64UrlEncode(SyncCrypto.GenerateRandomBytes(32)) + "|1766323500";
            QrMatrix qrMat = QrCodeEncoder.Encode(realUri);
            AssertTrue(qrMat.Version <= 6, "SE1 URI fits in V6-M (actual V" + qrMat.Version + ")");

            using (Bitmap bmp = qrMat.RenderToBitmap(4, 4))
            {
                int expectedPx = (qrMat.Size + 8) * 4;
                AssertEqual(expectedPx, bmp.Width, "Bitmap width includes 4-module quiet zone");
                AssertEqual(expectedPx, bmp.Height, "Bitmap height includes 4-module quiet zone");
                AssertEqual(Color.FromArgb(255, 255, 255), bmp.GetPixel(0, 0), "Top-left quiet zone white");
                AssertEqual(Color.FromArgb(0, 0, 0), bmp.GetPixel(4 * 4, 4 * 4), "Top-left finder corner black");
            }
        }

        private static void TestProtocolRejectedFlagAndLegacyWorkGuardCompat()
        {
            // 1. rejectedNightLockActive omitted when false, emitted when true
            StateExchangePayload normal = new StateExchangePayload
            {
                DeviceId = "abcd0123",
                DeviceName = "PC",
                SentAtMs = 1766323200000L,
                Flags = new SyncCategoryFlags(true, true, true, true),
                ActiveScheduledLockEndMs = 0L,
                RejectedNightLockActive = false,
                WorkGuard = new WorkGuardSyncData
                {
                    UpdatedAtMs = 100L,
                    SourceDeviceId = "abcd0123",
                    Enabled = true,
                    WorkStartHour = 11,
                    WorkStartMinute = 45,
                    WorkEndHour = 22,
                    WorkEndMinute = 15,
                    WorkDaysMask = 127,
                    EyeIntervalMinutes = 30,
                    EyeDurationSeconds = 50,
                    SedentaryMultiplier = 3,
                    SedentaryBreakMinutes = 8
                }
            };
            string normalJson = SyncProtocol.SerializeStateExchange(normal);
            AssertEqual(false, normalJson.Contains("rejectedNightLockActive"), "rejectedNightLockActive omitted when false");
            AssertTrue(normalJson.Contains("\"workStartHour\":9"), "Legacy default workStartHour=9 emitted");
            AssertTrue(normalJson.Contains("\"workStartMinute\":0"), "Legacy default workStartMinute=0 emitted");
            AssertTrue(normalJson.Contains("\"workEndHour\":18"), "Legacy default workEndHour=18 emitted");
            AssertTrue(normalJson.Contains("\"workEndMinute\":0"), "Legacy default workEndMinute=0 emitted");
            AssertTrue(normalJson.Contains("\"workDaysMask\":62"), "Legacy default workDaysMask=62 emitted");

            normal.RejectedNightLockActive = true;
            string rejectedJson = SyncProtocol.SerializeStateExchange(normal);
            AssertTrue(rejectedJson.Contains("\"rejectedNightLockActive\":true"), "rejectedNightLockActive emitted when true");

            StateExchangePayload parsedRejected;
            AssertTrue(SyncProtocol.TryDeserializeStateExchange(rejectedJson, out parsedRejected), "Parse rejectedNightLockActive=true");
            AssertEqual(true, parsedRejected.RejectedNightLockActive, "rejectedNightLockActive decoded true");
            AssertEqual(30, parsedRejected.WorkGuard.EyeIntervalMinutes, "Real WorkGuard interval preserved");
            AssertEqual(62, parsedRejected.WorkGuard.WorkDaysMask, "Legacy mask normalized to default");

            // 2. Non-bool rejectedNightLockActive rejected
            string badRejectedJson = rejectedJson.Replace("\"rejectedNightLockActive\":true", "\"rejectedNightLockActive\":\"yes\"");
            StateExchangePayload badOut;
            AssertEqual(false, SyncProtocol.TryDeserializeStateExchange(badRejectedJson, out badOut), "Non-bool rejectedNightLockActive rejected");

            // 3. Decoding workGuard WITHOUT the 5 legacy keys succeeds cleanly
            string slimJson =
                "{\"deviceId\":\"abcd0123\",\"deviceName\":\"Phone\",\"sentAtMs\":1766323200000," +
                "\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}," +
                "\"activeScheduledLockEndMs\":0," +
                "\"workGuard\":{\"updatedAtMs\":500,\"sourceDeviceId\":\"abcd0123\",\"enabled\":true," +
                "\"eyeIntervalMinutes\":20,\"eyeDurationSeconds\":35,\"sedentaryMultiplier\":2,\"sedentaryBreakMinutes\":6}}";
            StateExchangePayload slimOut;
            AssertTrue(SyncProtocol.TryDeserializeStateExchange(slimJson, out slimOut), "Missing legacy 5 workGuard keys accepted");
            AssertEqual(false, slimOut.RejectedNightLockActive, "Missing rejectedNightLockActive defaults false");
            AssertEqual(true, slimOut.WorkGuard.Enabled, "Slim workGuard enabled preserved");
            AssertEqual(20, slimOut.WorkGuard.EyeIntervalMinutes, "Slim workGuard eyeInterval preserved");
            AssertEqual(9, slimOut.WorkGuard.WorkStartHour, "Missing legacy hour defaulted to 9");
            AssertEqual(62, slimOut.WorkGuard.WorkDaysMask, "Missing legacy mask defaulted to 62");

            // 4. Out-of-range legacy ints safely ignored
            string wildLegacyJson =
                "{\"deviceId\":\"abcd0123\",\"deviceName\":\"Old\",\"sentAtMs\":1766323200000," +
                "\"flags\":{\"night\":true,\"audio\":true,\"work\":true,\"activity\":true}," +
                "\"activeScheduledLockEndMs\":0," +
                "\"workGuard\":{\"updatedAtMs\":500,\"sourceDeviceId\":\"abcd0123\",\"enabled\":false," +
                "\"workStartHour\":99,\"workStartMinute\":-5,\"workEndHour\":200,\"workEndMinute\":99,\"workDaysMask\":999," +
                "\"eyeIntervalMinutes\":25,\"eyeDurationSeconds\":40,\"sedentaryMultiplier\":2,\"sedentaryBreakMinutes\":5}}";
            StateExchangePayload wildOut;
            AssertTrue(SyncProtocol.TryDeserializeStateExchange(wildLegacyJson, out wildOut), "Out-of-range legacy fields safely ignored");
            AssertEqual(9, wildOut.WorkGuard.WorkStartHour, "Ignored legacy start hour defaults 9");
            AssertEqual(62, wildOut.WorkGuard.WorkDaysMask, "Ignored legacy mask defaults 62");
        }

        private static void TestZeroVsZeroInitialConvergenceAndLastSyncEvent()
        {
            // Verify ApplyRemoteState does NOT overwrite local deprecated work-window fields
            AppSettings localWork = new AppSettings();
            localWork.SyncPaired = true;
            localWork.WorkStartHour = 10;
            localWork.WorkEndHour = 19;
            localWork.WorkEnabledDays = new bool[] { true, false, true, false, true, false, true };
            localWork.MarkWorkGuardModified(100L);
            StateExchangePayload remoteWork = new StateExchangePayload
            {
                DeviceId = "peer",
                SentAtMs = 5000L,
                Flags = new SyncCategoryFlags(false, false, true, false),
                WorkGuard = new WorkGuardSyncData
                {
                    UpdatedAtMs = 5000L,
                    SourceDeviceId = "peer",
                    Enabled = true,
                    WorkStartHour = 8,
                    WorkEndHour = 17,
                    WorkDaysMask = 62,
                    EyeIntervalMinutes = 30,
                    EyeDurationSeconds = 45,
                    SedentaryMultiplier = 3,
                    SedentaryBreakMinutes = 7
                }
            };
            SyncConflictResolver.ApplyRemoteState(localWork, remoteWork, 5000L, 0L, true, TimeZoneInfo.Utc);
            AssertEqual(true, localWork.SedentaryGuardEnabled, "Active work field applied");
            AssertEqual(30, localWork.EyeCareIntervalMinutes, "Active interval applied");
            AssertEqual(10, localWork.WorkStartHour, "Legacy WorkStartHour untouched");
            AssertEqual(19, localWork.WorkEndHour, "Legacy WorkEndHour untouched");
            AssertEqual(true, localWork.WorkEnabledDays[0], "Legacy WorkEnabledDays untouched");

            // End-to-end 0 vs 0 initial convergence over loopback
            DateTime fixedNow = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
            long nowMs = SyncPlatformHelper.ToEpochMs(fixedNow);
            AppSettings hostSettings = new AppSettings();
            hostSettings.DeviceId = "aaaa1111bbbb2222";
            hostSettings.StartHour = 2;
            hostSettings.StartMinute = 0;
            hostSettings.MusicVolumePercent = 75;
            hostSettings.EyeCareIntervalMinutes = 30;
            // All three category timestamps intentionally left empty (0)!

            ManualResetEvent settingsChangedEv = new ManualResetEvent(false);
            ManualResetEvent lastSyncUpdatedEv = new ManualResetEvent(false);
            string persistedLastSync = "";
            string persistedPeerIp = "";

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, new FakeKeyProtector(), delegate { return fixedNow; }, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, false, true, true))
            {
                coord.RemoteSettingsApplied += delegate(AppSettings updated, SyncMergeResult merge)
                {
                    if (!string.IsNullOrEmpty(updated.NightScheduleUpdatedAtUtc)
                        && !string.IsNullOrEmpty(updated.AudioPrefsUpdatedAtUtc)
                        && !string.IsNullOrEmpty(updated.WorkGuardUpdatedAtUtc))
                    {
                        settingsChangedEv.Set();
                    }
                };
                coord.LastSyncUtcUpdated += delegate(string iso, string ip)
                {
                    persistedLastSync = iso;
                    persistedPeerIp = ip;
                    lastSyncUpdatedEv.Set();
                };
                coord.Start();

                PairingSessionInfo session = coord.StartPairingSession();
                SyncPairingClientResult pairRes = SyncCoordinator.RunPairingClient(
                    "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(session.Pin6),
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), nowMs, true);
                AssertTrue(pairRes.Success, "Paired");

                byte[] encKey = SyncCrypto.DeriveEncKey(pairRes.MasterKey);
                byte[] macKey = SyncCrypto.DeriveMacKey(pairRes.MasterKey);

                // Round 1: Android sends ts=0 with 01:30 -> Windows wins 0 vs 0 AND stamps nowMs!
                using (TcpClient c1 = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream s1 = c1.GetStream())
                {
                    s1.ReadTimeout = 3000;
                    StateExchangePayload androidZero = new StateExchangePayload
                    {
                        DeviceId = "9f8e7d6c5b4a3210",
                        DeviceName = "Phone",
                        SentAtMs = nowMs,
                        Flags = new SyncCategoryFlags(true, true, true, true),
                        NightSchedule = new NightScheduleSyncData { UpdatedAtMs = 0L, SourceDeviceId = "", ScheduleEnabled = true, StartHour = 1, StartMinute = 30, DurationMinutes = 60, EnabledDaysMask = 127, PreWarningMinutes = 5, ReminderMessage = "phone" },
                        AudioPrefs = new AudioPrefsSyncData { UpdatedAtMs = 0L, SourceDeviceId = "", ReminderMode = "AudioOnly", MusicVolumePercent = 40, AutoMuteOnLock = true },
                        WorkGuard = new WorkGuardSyncData { UpdatedAtMs = 0L, SourceDeviceId = "", Enabled = false, EyeIntervalMinutes = 20, EyeDurationSeconds = 30, SedentaryMultiplier = 2, SedentaryBreakMinutes = 5 }
                    };
                    byte[] f1 = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(androidZero));
                    s1.Write(f1, 0, f1.Length);
                    s1.Flush();

                    SyncMsgType t1;
                    string j1;
                    AssertTrue(ReadNextSes1(s1, encKey, macKey, nowMs, out t1, out j1), "Read round 1 reply");
                    AssertEqual(SyncMsgType.StateExchange, t1, "Single StateExchange reply");
                    StateExchangePayload reply1;
                    AssertTrue(SyncProtocol.TryDeserializeStateExchange(j1, out reply1), "Deserialize round 1 reply");
                    AssertEqual(2, reply1.NightSchedule.StartHour, "Windows 02:00 wins 0 vs 0");
                    AssertEqual(nowMs, reply1.NightSchedule.UpdatedAtMs, "Night stamped with nowMs");
                    AssertEqual("aaaa1111bbbb2222", reply1.NightSchedule.SourceDeviceId, "Night stamped with host DeviceId");
                    AssertEqual(75, reply1.AudioPrefs.MusicVolumePercent, "Windows audio wins 0 vs 0");
                    AssertEqual(nowMs, reply1.AudioPrefs.UpdatedAtMs, "Audio stamped with nowMs");
                    AssertEqual(30, reply1.WorkGuard.EyeIntervalMinutes, "Windows work wins 0 vs 0");
                    AssertEqual(nowMs, reply1.WorkGuard.UpdatedAtMs, "Work stamped with nowMs");
                    AssertTrue(settingsChangedEv.WaitOne(2000), "RemoteSettingsApplied fired to persist 0 vs 0 stamps");
                }

                // Round 2: Android sends older/same timestamp (merge.SettingsChanged == false) -> LastSyncUtcUpdated MUST fire!
                using (TcpClient c2 = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream s2 = c2.GetStream())
                {
                    s2.ReadTimeout = 3000;
                    StateExchangePayload androidOlder = new StateExchangePayload
                    {
                        DeviceId = "9f8e7d6c5b4a3210",
                        DeviceName = "Phone",
                        SentAtMs = nowMs,
                        Flags = new SyncCategoryFlags(true, true, true, true),
                        NightSchedule = new NightScheduleSyncData { UpdatedAtMs = nowMs - 1000L, SourceDeviceId = "9f8e7d6c5b4a3210", ScheduleEnabled = true, StartHour = 1, StartMinute = 0, DurationMinutes = 60, EnabledDaysMask = 127, PreWarningMinutes = 5, ReminderMessage = "old" }
                    };
                    byte[] f2 = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(androidOlder));
                    s2.Write(f2, 0, f2.Length);
                    s2.Flush();

                    SyncMsgType t2;
                    string j2;
                    AssertTrue(ReadNextSes1(s2, encKey, macKey, nowMs, out t2, out j2), "Read round 2 reply");
                    AssertTrue(lastSyncUpdatedEv.WaitOne(2000), "LastSyncUtcUpdated fired even when SettingsChanged == false");
                    AssertTrue(!string.IsNullOrEmpty(persistedLastSync), "LastSyncUtc ISO populated");
                    AssertEqual("127.0.0.1", persistedPeerIp, "Peer IP populated");
                }
            }
        }

        private static void TestLiveness45sWindowEofNonOfflineAndPendingPush()
        {
            DateTime virtualNow = new DateTime(2026, 12, 24, 15, 0, 0, DateTimeKind.Utc);
            object clockLock = new object();
            Func<DateTime> clock = delegate { lock (clockLock) { return virtualNow; } };
            Action<int> advanceSec = delegate(int sec) { lock (clockLock) { virtualNow = virtualNow.AddSeconds(sec); } };

            AppSettings hostSettings = new AppSettings();
            hostSettings.DeviceId = "1234567890abcdef";
            List<SyncConnectionState> statesAfterPair = new List<SyncConnectionState>();
            bool tracking = false;
            object historyLock = new object();

            using (SyncCoordinator coord = new SyncCoordinator(
                hostSettings, new FakeKeyProtector(), clock, delegate { return 0L; },
                TimeZoneInfo.Utc, 0, 0, false, true, true))
            {
                coord.StatusChanged += delegate(SyncStatusSnapshot snap)
                {
                    lock (historyLock)
                    {
                        if (tracking)
                        {
                            statesAfterPair.Add(snap.State);
                        }
                    }
                };
                coord.Start();

                PairingSessionInfo session = coord.StartPairingSession();
                long pairMs = SyncPlatformHelper.ToEpochMs(clock());
                SyncPairingClientResult pairRes = SyncCoordinator.RunPairingClient(
                    "127.0.0.1", coord.TcpListenPort, "pin", "", Encoding.UTF8.GetBytes(session.Pin6),
                    "9f8e7d6c5b4a3210", "Phone", "android", new SyncCategoryFlags(), pairMs, true);
                AssertTrue(pairRes.Success, "Paired");

                lock (historyLock) { tracking = true; }
                // Wait briefly for server EOF handler after RunPairingClient closed its socket.
                Thread.Sleep(250);
                AssertEqual(SyncConnectionState.Connected, coord.GetStatusSnapshot().State, "Remains Connected after pairing socket EOF");

                byte[] encKey = SyncCrypto.DeriveEncKey(pairRes.MasterKey);
                byte[] macKey = SyncCrypto.DeriveMacKey(pairRes.MasterKey);

                // Perform 3 short-lived exchanges at +10s, +20s, +30s
                for (int round = 0; round < 3; round++)
                {
                    advanceSec(10);
                    long nowMs = SyncPlatformHelper.ToEpochMs(clock());
                    using (TcpClient c = new TcpClient("127.0.0.1", coord.TcpListenPort))
                    using (NetworkStream s = c.GetStream())
                    {
                        s.ReadTimeout = 3000;
                        StateExchangePayload st = SyncConflictResolver.BuildStateExchangePayload(new AppSettings { DeviceId = "9f8e7d6c5b4a3210" }, nowMs, 0L);
                        byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, nowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(st));
                        s.Write(frame, 0, frame.Length);
                        s.Flush();
                        SyncMsgType rt;
                        string rj;
                        AssertTrue(ReadNextSes1(s, encKey, macKey, nowMs, out rt, out rj), "Read round " + round);
                    }
                    Thread.Sleep(100);
                    AssertEqual(SyncConnectionState.Connected, coord.GetStatusSnapshot().State, "Still Connected after short-lived EOF round " + round);
                }

                lock (historyLock)
                {
                    for (int i = 0; i < statesAfterPair.Count; i++)
                    {
                        AssertTrue(statesAfterPair[i] != SyncConnectionState.Offline, "Must have ZERO Offline flashes during short-lived exchanges");
                    }
                }

                // Pending local push flag set when no active socket, cleared after StateExchange reply
                AppSettings modified = hostSettings.Clone();
                modified.SyncPaired = true;
                modified.SyncPairedKeyProtected = new FakeKeyProtector().Protect(pairRes.MasterKey);
                modified.SyncPeerDeviceId = "9f8e7d6c5b4a3210";
                modified.StartHour = 3;
                modified.MarkNightScheduleModified(SyncPlatformHelper.ToEpochMs(clock()));
                AssertEqual(false, coord.NotifyLocalSettingsChanged(modified), "No active socket push returns false");
                AssertEqual(true, coord.HasPendingLocalPush, "HasPendingLocalPush set true");

                long pushNowMs = SyncPlatformHelper.ToEpochMs(clock());
                using (TcpClient c = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream s = c.GetStream())
                {
                    s.ReadTimeout = 3000;
                    StateExchangePayload st = SyncConflictResolver.BuildStateExchangePayload(new AppSettings { DeviceId = "9f8e7d6c5b4a3210" }, pushNowMs, 0L);
                    byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, pushNowMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(st));
                    s.Write(frame, 0, frame.Length);
                    s.Flush();
                    SyncMsgType rt;
                    string rj;
                    AssertTrue(ReadNextSes1(s, encKey, macKey, pushNowMs, out rt, out rj), "Read reply after pending push");
                    StateExchangePayload replyPayload;
                    AssertTrue(SyncProtocol.TryDeserializeStateExchange(rj, out replyPayload), "Parse reply after pending push");
                    AssertEqual(3, replyPayload.NightSchedule.StartHour, "Pending local change delivered in next StateExchange reply");
                }
                Thread.Sleep(100);
                AssertEqual(false, coord.HasPendingLocalPush, "HasPendingLocalPush cleared after reply write");

                // Liveness boundary: +44s STILL Connected; +46s transitions to Offline!
                advanceSec(44);
                coord.EvaluateLiveness();
                AssertEqual(SyncConnectionState.Connected, coord.GetStatusSnapshot().State, "At +44s still Connected");

                advanceSec(2);
                coord.EvaluateLiveness();
                SyncStatusSnapshot offlineSnap = coord.GetStatusSnapshot();
                AssertEqual(SyncConnectionState.Offline, offlineSnap.State, "At +46s transitions to Offline");
                AssertEqual(true, offlineSnap.IsFirewallHintVisible, "Firewall hint shown after >45s timeout");

                // Next contact recovers smoothly to Connected
                long recoverMs = SyncPlatformHelper.ToEpochMs(clock());
                using (TcpClient c = new TcpClient("127.0.0.1", coord.TcpListenPort))
                using (NetworkStream s = c.GetStream())
                {
                    s.ReadTimeout = 3000;
                    StateExchangePayload st = SyncConflictResolver.BuildStateExchangePayload(new AppSettings { DeviceId = "9f8e7d6c5b4a3210" }, recoverMs, 0L);
                    byte[] frame = SyncCrypto.BuildSes1Packet(SyncMsgType.StateExchange, recoverMs, SyncCrypto.GenerateRandomBytes(16), SyncCrypto.GenerateRandomBytes(16), encKey, macKey, SyncProtocol.SerializeStateExchange(st));
                    s.Write(frame, 0, frame.Length);
                    s.Flush();
                    SyncMsgType rt;
                    string rj;
                    AssertTrue(ReadNextSes1(s, encKey, macKey, recoverMs, out rt, out rj), "Read recover reply");
                }
                AssertEqual(SyncConnectionState.Connected, coord.GetStatusSnapshot().State, "Recovered to Connected");
            }
        }

        private static bool ReadNextSes1(NetworkStream stream, byte[] encKey, byte[] macKey, long nowMs, out SyncMsgType msgType, out string json)
        {
            msgType = SyncMsgType.Error;
            json = null;
            byte[] hdr = new byte[SyncConstants.Ses1HeaderBytes];
            if (!LanSyncTransport.ReadExact(stream, hdr, 0, hdr.Length)) return false;
            long ts;
            byte[] n;
            byte[] iv;
            int ctLen;
            string err;
            if (!SyncCrypto.TryParseSes1Header(hdr, out msgType, out ts, out n, out iv, out ctLen, out err)) return false;
            byte[] ct = new byte[ctLen];
            byte[] tag = new byte[SyncConstants.Ses1TagBytes];
            if (!LanSyncTransport.ReadExact(stream, ct, 0, ctLen) || !LanSyncTransport.ReadExact(stream, tag, 0, tag.Length)) return false;
            return SyncCrypto.TryVerifyAndDecryptSes1Frame(hdr, ct, tag, encKey, macKey, nowMs, null, out msgType, out json, out ts, out err);
        }

        private static byte[] SubArray(byte[] src, int offset, int length)
        {
            byte[] copy = new byte[length];
            Buffer.BlockCopy(src, offset, copy, 0, length);
            return copy;
        }
    }
}

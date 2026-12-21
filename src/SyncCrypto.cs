using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SleepEnforcer
{
    public sealed class SyncReplayCache
    {
        private sealed class CacheEntry
        {
            public string Key;
            public long TimestampMs;
        }

        private readonly long _ttlMs;
        private readonly int _maxEntries;
        private readonly object _sync = new object();
        private readonly Queue<CacheEntry> _queue = new Queue<CacheEntry>();
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

        public SyncReplayCache()
            : this(SyncConstants.ReplayCacheTtlMs, SyncConstants.ReplayCacheMaxEntries)
        {
        }

        public SyncReplayCache(long ttlMs, int maxEntries)
        {
            _ttlMs = ttlMs > 0 ? ttlMs : SyncConstants.ReplayCacheTtlMs;
            _maxEntries = maxEntries > 0 ? maxEntries : SyncConstants.ReplayCacheMaxEntries;
        }

        public bool TryAcceptNonce(byte[] nonce, long nowUtcMs)
        {
            if (nonce == null || nonce.Length == 0)
            {
                return false;
            }
            string key = SyncCrypto.BytesToHexLower(nonce);
            lock (_sync)
            {
                PruneExpiredLocked(nowUtcMs);
                if (_seen.Contains(key))
                {
                    return false;
                }
                while (_queue.Count >= _maxEntries)
                {
                    CacheEntry oldest = _queue.Dequeue();
                    _seen.Remove(oldest.Key);
                }
                _seen.Add(key);
                _queue.Enqueue(new CacheEntry { Key = key, TimestampMs = nowUtcMs });
                return true;
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _queue.Clear();
                _seen.Clear();
            }
        }

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _seen.Count;
                }
            }
        }

        private void PruneExpiredLocked(long nowUtcMs)
        {
            while (_queue.Count > 0)
            {
                CacheEntry head = _queue.Peek();
                if (nowUtcMs - head.TimestampMs > _ttlMs || head.TimestampMs - nowUtcMs > _ttlMs)
                {
                    _queue.Dequeue();
                    _seen.Remove(head.Key);
                }
                else
                {
                    break;
                }
            }
        }
    }

    public static class SyncCrypto
    {
        private static readonly byte[] PairDomainPrefix = Encoding.UTF8.GetBytes("SleepEnforcer/v1/pair/");
        private static readonly byte[] MasterDomainPrefix = Encoding.UTF8.GetBytes("SleepEnforcer/v1/master/");
        private static readonly byte[] EncLabel = Encoding.UTF8.GetBytes("SleepEnforcer/v1/enc");
        private static readonly byte[] MacLabel = Encoding.UTF8.GetBytes("SleepEnforcer/v1/mac");
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private static readonly byte[] Ses1Magic = new byte[] { (byte)'S', (byte)'E', (byte)'S', (byte)'1' };
        private static readonly byte[] Sep1Magic = new byte[] { (byte)'S', (byte)'E', (byte)'P', (byte)'1' };
        private static readonly byte[] Seb1Magic = new byte[] { (byte)'S', (byte)'E', (byte)'B', (byte)'1' };
        private static readonly byte[] Eck1Magic = new byte[] { 0x45, 0x43, 0x4B, 0x31 };

        public static byte[] GenerateRandomBytes(int length)
        {
            if (length <= 0)
            {
                throw new ArgumentOutOfRangeException("length");
            }
            byte[] buf = new byte[length];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            return buf;
        }

        public static string GenerateHexId16()
        {
            return BytesToHexLower(GenerateRandomBytes(8));
        }

        public static string GeneratePin6()
        {
            const uint range = 1000000u;
            const uint limit = (uint.MaxValue / range) * range;
            byte[] buf = new byte[4];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                while (true)
                {
                    rng.GetBytes(buf);
                    uint value = BitConverter.ToUInt32(buf, 0);
                    if (value < limit)
                    {
                        uint pin = value % range;
                        return pin.ToString("D6", CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        public static string BytesToHexLower(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static bool TryHexToBytes(string hex, out byte[] bytes)
        {
            bytes = null;
            if (string.IsNullOrEmpty(hex) || (hex.Length % 2) != 0)
            {
                return false;
            }
            byte[] result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                int hi = ParseHexNibble(hex[i * 2]);
                int lo = ParseHexNibble(hex[i * 2 + 1]);
                if (hi < 0 || lo < 0)
                {
                    return false;
                }
                result[i] = (byte)((hi << 4) | lo);
            }
            bytes = result;
            return true;
        }

        private static int ParseHexNibble(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        public static string Base64UrlEncode(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return "";
            }
            return Convert.ToBase64String(data)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }

        public static bool TryBase64UrlDecode(string text, out byte[] bytes)
        {
            bytes = null;
            if (text == null)
            {
                return false;
            }
            if (text.Length == 0)
            {
                bytes = new byte[0];
                return true;
            }
            if ((text.Length % 4) == 1)
            {
                return false;
            }

            StringBuilder sb = new StringBuilder(text.Length + 2);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                }
                else if (c == '-')
                {
                    sb.Append('+');
                }
                else if (c == '_')
                {
                    sb.Append('/');
                }
                else
                {
                    return false;
                }
            }

            int mod = text.Length % 4;
            if (mod == 2) sb.Append("==");
            else if (mod == 3) sb.Append('=');

            try
            {
                bytes = Convert.FromBase64String(sb.ToString());
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }
            return ConstantTimeEquals(a, 0, b, 0, a.Length);
        }

        public static bool ConstantTimeEquals(byte[] a, int offsetA, byte[] b, int offsetB, int length)
        {
            if (a == null || b == null || length < 0)
            {
                return false;
            }
            if (offsetA < 0 || offsetB < 0 || offsetA + length > a.Length || offsetB + length > b.Length)
            {
                return false;
            }
            int diff = 0;
            for (int i = 0; i < length; i++)
            {
                diff |= (a[offsetA + i] ^ b[offsetB + i]);
            }
            return diff == 0;
        }

        public static ushort ReadUInt16BE(byte[] buf, int offset)
        {
            return (ushort)((buf[offset] << 8) | buf[offset + 1]);
        }

        public static void WriteUInt16BE(byte[] buf, int offset, ushort value)
        {
            buf[offset] = (byte)((value >> 8) & 0xFF);
            buf[offset + 1] = (byte)(value & 0xFF);
        }

        public static uint ReadUInt32BE(byte[] buf, int offset)
        {
            return ((uint)buf[offset] << 24)
                | ((uint)buf[offset + 1] << 16)
                | ((uint)buf[offset + 2] << 8)
                | (uint)buf[offset + 3];
        }

        public static void WriteUInt32BE(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)((value >> 24) & 0xFF);
            buf[offset + 1] = (byte)((value >> 16) & 0xFF);
            buf[offset + 2] = (byte)((value >> 8) & 0xFF);
            buf[offset + 3] = (byte)(value & 0xFF);
        }

        public static long ReadInt64BE(byte[] buf, int offset)
        {
            ulong hi = ReadUInt32BE(buf, offset);
            ulong lo = ReadUInt32BE(buf, offset + 4);
            return unchecked((long)((hi << 32) | lo));
        }

        public static void WriteInt64BE(byte[] buf, int offset, long value)
        {
            ulong u = unchecked((ulong)value);
            WriteUInt32BE(buf, offset, (uint)(u >> 32));
            WriteUInt32BE(buf, offset + 4, (uint)(u & 0xFFFFFFFFUL));
        }

        public static byte[] Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return sha.ComputeHash(data);
            }
        }

        public static byte[] HmacSha256(byte[] key, byte[] data)
        {
            return HmacSha256(key, data, 0, data.Length);
        }

        public static byte[] HmacSha256(byte[] key, byte[] data, int offset, int count)
        {
            using (HMACSHA256 hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(data, offset, count);
            }
        }

        public static ECDiffieHellmanCng CreateP256KeyPair()
        {
            CngKey key = CngKey.Create(CngAlgorithm.ECDiffieHellmanP256);
            ECDiffieHellmanCng ecdh = new ECDiffieHellmanCng(key);
            ecdh.KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash;
            ecdh.HashAlgorithm = CngAlgorithm.Sha256;
            ecdh.SecretPrepend = null;
            ecdh.SecretAppend = null;
            return ecdh;
        }

        public static byte[] ExportPublicKeySec1(ECDiffieHellmanCng key)
        {
            if (key == null)
            {
                throw new ArgumentNullException("key");
            }
            byte[] cngBlob = key.Key.Export(CngKeyBlobFormat.EccPublicBlob);
            return CngPublicBlobToSec1(cngBlob);
        }

        public static byte[] CngPublicBlobToSec1(byte[] cngBlob)
        {
            if (cngBlob == null || cngBlob.Length != 72)
            {
                throw new ArgumentException("CNG P-256 ECCPUBLICBLOB must be 72 bytes.", "cngBlob");
            }
            if (cngBlob[0] != Eck1Magic[0] || cngBlob[1] != Eck1Magic[1]
                || cngBlob[2] != Eck1Magic[2] || cngBlob[3] != Eck1Magic[3])
            {
                throw new ArgumentException("Invalid CNG ECCPUBLICBLOB magic (expected ECK1).", "cngBlob");
            }
            if (cngBlob[4] != 0x20 || cngBlob[5] != 0x00 || cngBlob[6] != 0x00 || cngBlob[7] != 0x00)
            {
                throw new ArgumentException("Invalid CNG ECCPUBLICBLOB key size (expected 32 bytes LE).", "cngBlob");
            }

            byte[] sec1 = new byte[65];
            sec1[0] = 0x04;
            Buffer.BlockCopy(cngBlob, 8, sec1, 1, 64);
            return sec1;
        }

        public static byte[] Sec1ToCngPublicBlob(byte[] sec1)
        {
            if (sec1 == null || sec1.Length != 65 || sec1[0] != 0x04)
            {
                throw new ArgumentException("SEC1 uncompressed P-256 public key must be 65 bytes starting with 0x04.", "sec1");
            }
            byte[] cngBlob = new byte[72];
            Buffer.BlockCopy(Eck1Magic, 0, cngBlob, 0, 4);
            cngBlob[4] = 0x20;
            cngBlob[5] = 0x00;
            cngBlob[6] = 0x00;
            cngBlob[7] = 0x00;
            Buffer.BlockCopy(sec1, 1, cngBlob, 8, 64);
            return cngBlob;
        }

        public static byte[] DeriveEcdhHash(ECDiffieHellmanCng localKey, byte[] remoteSec1Pub65)
        {
            if (localKey == null) throw new ArgumentNullException("localKey");
            byte[] remoteBlob = Sec1ToCngPublicBlob(remoteSec1Pub65);
            localKey.KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash;
            localKey.HashAlgorithm = CngAlgorithm.Sha256;
            localKey.SecretPrepend = null;
            localKey.SecretAppend = null;
            using (CngKey remoteKey = CngKey.Import(remoteBlob, CngKeyBlobFormat.EccPublicBlob))
            {
                return localKey.DeriveKeyMaterial(remoteKey);
            }
        }

        public static byte[] ComputeTranscriptHash(string sessionIdHex, byte[] hostPubSec1_65, byte[] clientPubSec1_65)
        {
            if (sessionIdHex == null) throw new ArgumentNullException("sessionIdHex");
            if (hostPubSec1_65 == null || hostPubSec1_65.Length != 65) throw new ArgumentException("Host pubkey must be 65B SEC1.", "hostPubSec1_65");
            if (clientPubSec1_65 == null || clientPubSec1_65.Length != 65) throw new ArgumentException("Client pubkey must be 65B SEC1.", "clientPubSec1_65");

            byte[] sessionBytes = Encoding.UTF8.GetBytes(sessionIdHex);
            byte[] combined = new byte[sessionBytes.Length + 65 + 65];
            Buffer.BlockCopy(sessionBytes, 0, combined, 0, sessionBytes.Length);
            Buffer.BlockCopy(hostPubSec1_65, 0, combined, sessionBytes.Length, 65);
            Buffer.BlockCopy(clientPubSec1_65, 0, combined, sessionBytes.Length + 65, 65);
            return Sha256(combined);
        }

        public static byte[] DerivePairBaseKey(byte[] ecdhHash, byte[] pairSecretBytes, byte[] transcriptHash)
        {
            if (ecdhHash == null || ecdhHash.Length != 32) throw new ArgumentException("ecdhHash must be 32 bytes.", "ecdhHash");
            if (pairSecretBytes == null || pairSecretBytes.Length == 0) throw new ArgumentException("pairSecretBytes must not be empty.", "pairSecretBytes");
            if (transcriptHash == null || transcriptHash.Length != 32) throw new ArgumentException("transcriptHash must be 32 bytes.", "transcriptHash");

            byte[] data = new byte[PairDomainPrefix.Length + pairSecretBytes.Length + transcriptHash.Length];
            int pos = 0;
            Buffer.BlockCopy(PairDomainPrefix, 0, data, pos, PairDomainPrefix.Length);
            pos += PairDomainPrefix.Length;
            Buffer.BlockCopy(pairSecretBytes, 0, data, pos, pairSecretBytes.Length);
            pos += pairSecretBytes.Length;
            Buffer.BlockCopy(transcriptHash, 0, data, pos, transcriptHash.Length);
            return HmacSha256(ecdhHash, data);
        }

        public static byte[] DeriveMasterKey(byte[] ecdhHash, byte[] pairBaseKey, byte[] hostNonce16, byte[] clientNonce16)
        {
            if (ecdhHash == null || ecdhHash.Length != 32) throw new ArgumentException("ecdhHash must be 32 bytes.", "ecdhHash");
            if (pairBaseKey == null || pairBaseKey.Length != 32) throw new ArgumentException("pairBaseKey must be 32 bytes.", "pairBaseKey");
            if (hostNonce16 == null || hostNonce16.Length != 16) throw new ArgumentException("hostNonce16 must be 16 bytes.", "hostNonce16");
            if (clientNonce16 == null || clientNonce16.Length != 16) throw new ArgumentException("clientNonce16 must be 16 bytes.", "clientNonce16");

            byte[] data = new byte[MasterDomainPrefix.Length + 32 + 16 + 16];
            int pos = 0;
            Buffer.BlockCopy(MasterDomainPrefix, 0, data, pos, MasterDomainPrefix.Length);
            pos += MasterDomainPrefix.Length;
            Buffer.BlockCopy(pairBaseKey, 0, data, pos, 32);
            pos += 32;
            Buffer.BlockCopy(hostNonce16, 0, data, pos, 16);
            pos += 16;
            Buffer.BlockCopy(clientNonce16, 0, data, pos, 16);
            return HmacSha256(ecdhHash, data);
        }

        public static byte[] DeriveEncKey(byte[] baseOrMasterKey)
        {
            if (baseOrMasterKey == null || baseOrMasterKey.Length != 32)
            {
                throw new ArgumentException("Key must be 32 bytes.", "baseOrMasterKey");
            }
            return HmacSha256(baseOrMasterKey, EncLabel);
        }

        public static byte[] DeriveMacKey(byte[] baseOrMasterKey)
        {
            if (baseOrMasterKey == null || baseOrMasterKey.Length != 32)
            {
                throw new ArgumentException("Key must be 32 bytes.", "baseOrMasterKey");
            }
            return HmacSha256(baseOrMasterKey, MacLabel);
        }

        public static byte[] EncryptAesCbcPkcs7(byte[] encKey, byte[] iv, byte[] plaintext)
        {
            if (encKey == null || encKey.Length != 32) throw new ArgumentException("encKey must be 32 bytes.", "encKey");
            if (iv == null || iv.Length != 16) throw new ArgumentException("iv must be 16 bytes.", "iv");
            if (plaintext == null) throw new ArgumentNullException("plaintext");

            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using (ICryptoTransform encryptor = aes.CreateEncryptor())
                {
                    return encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
                }
            }
        }

        public static byte[] DecryptAesCbcPkcs7(byte[] encKey, byte[] iv, byte[] ciphertext)
        {
            if (encKey == null || encKey.Length != 32) throw new ArgumentException("encKey must be 32 bytes.", "encKey");
            if (iv == null || iv.Length != 16) throw new ArgumentException("iv must be 16 bytes.", "iv");
            if (ciphertext == null || ciphertext.Length < 16 || (ciphertext.Length % 16) != 0)
            {
                throw new ArgumentException("ciphertext length must be a positive multiple of 16.", "ciphertext");
            }

            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using (ICryptoTransform decryptor = aes.CreateDecryptor())
                {
                    return decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
                }
            }
        }

        public static byte[] BuildSes1Packet(
            SyncMsgType msgType,
            long timestampEpochMs,
            byte[] nonce16,
            byte[] iv16,
            byte[] encKey,
            byte[] macKey,
            string json)
        {
            if (!SyncProtocol.IsKnownMsgType((byte)msgType))
            {
                throw new ArgumentOutOfRangeException("msgType");
            }
            if (nonce16 == null || nonce16.Length != 16) throw new ArgumentException("nonce16 must be 16 bytes.", "nonce16");
            if (iv16 == null || iv16.Length != 16) throw new ArgumentException("iv16 must be 16 bytes.", "iv16");
            if (encKey == null || encKey.Length != 32) throw new ArgumentException("encKey must be 32 bytes.", "encKey");
            if (macKey == null || macKey.Length != 32) throw new ArgumentException("macKey must be 32 bytes.", "macKey");
            if (json == null) throw new ArgumentNullException("json");

            byte[] plaintext = StrictUtf8.GetBytes(json);
            byte[] ciphertext = EncryptAesCbcPkcs7(encKey, iv16, plaintext);
            if (ciphertext.Length < SyncConstants.MinSes1CiphertextBytes
                || ciphertext.Length > SyncConstants.MaxSes1CiphertextBytes
                || (ciphertext.Length % 16) != 0)
            {
                throw new InvalidOperationException("SES1 ciphertext size out of allowed bounds.");
            }

            byte[] frame = new byte[SyncConstants.Ses1HeaderBytes + ciphertext.Length + SyncConstants.Ses1TagBytes];
            Buffer.BlockCopy(Ses1Magic, 0, frame, 0, 4);
            frame[4] = SyncConstants.ProtocolVersion;
            frame[5] = (byte)msgType;
            WriteUInt16BE(frame, 6, 0);
            WriteInt64BE(frame, 8, timestampEpochMs);
            Buffer.BlockCopy(nonce16, 0, frame, 16, 16);
            Buffer.BlockCopy(iv16, 0, frame, 32, 16);
            WriteUInt32BE(frame, 48, (uint)ciphertext.Length);
            Buffer.BlockCopy(ciphertext, 0, frame, 52, ciphertext.Length);

            byte[] tag = HmacSha256(macKey, frame, 0, SyncConstants.Ses1HeaderBytes + ciphertext.Length);
            Buffer.BlockCopy(tag, 0, frame, SyncConstants.Ses1HeaderBytes + ciphertext.Length, SyncConstants.Ses1TagBytes);
            return frame;
        }

        public static bool TryParseSes1Header(
            byte[] header52,
            out SyncMsgType msgType,
            out long timestampEpochMs,
            out byte[] nonce16,
            out byte[] iv16,
            out int ciphertextLen,
            out string errorCode)
        {
            msgType = SyncMsgType.Error;
            timestampEpochMs = 0L;
            nonce16 = null;
            iv16 = null;
            ciphertextLen = 0;
            errorCode = "";

            if (header52 == null || header52.Length != SyncConstants.Ses1HeaderBytes)
            {
                errorCode = "bad_header_len";
                return false;
            }
            if (header52[0] != Ses1Magic[0] || header52[1] != Ses1Magic[1]
                || header52[2] != Ses1Magic[2] || header52[3] != Ses1Magic[3])
            {
                errorCode = "bad_magic";
                return false;
            }
            if (header52[4] != SyncConstants.ProtocolVersion)
            {
                errorCode = "bad_version";
                return false;
            }
            if (!SyncProtocol.IsKnownMsgType(header52[5]))
            {
                errorCode = "bad_msg_type";
                return false;
            }
            if (ReadUInt16BE(header52, 6) != 0)
            {
                errorCode = "bad_flags";
                return false;
            }

            uint ctLen = ReadUInt32BE(header52, 48);
            if (ctLen < (uint)SyncConstants.MinSes1CiphertextBytes
                || ctLen > (uint)SyncConstants.MaxSes1CiphertextBytes
                || (ctLen % 16u) != 0u)
            {
                errorCode = "bad_ciphertext_len";
                return false;
            }

            msgType = (SyncMsgType)header52[5];
            timestampEpochMs = ReadInt64BE(header52, 8);
            nonce16 = new byte[16];
            Buffer.BlockCopy(header52, 16, nonce16, 0, 16);
            iv16 = new byte[16];
            Buffer.BlockCopy(header52, 32, iv16, 0, 16);
            ciphertextLen = (int)ctLen;
            return true;
        }

        public static bool TryVerifyAndDecryptSes1Frame(
            byte[] header52,
            byte[] ciphertext,
            byte[] macTag32,
            byte[] encKey,
            byte[] macKey,
            long localUtcMs,
            SyncReplayCache replayCache,
            out SyncMsgType msgType,
            out string json,
            out long timestampEpochMs,
            out string errorCode)
        {
            msgType = SyncMsgType.Error;
            json = null;
            timestampEpochMs = 0L;
            errorCode = "";

            byte[] nonce16;
            byte[] iv16;
            int expectedCtLen;
            if (!TryParseSes1Header(header52, out msgType, out timestampEpochMs, out nonce16, out iv16, out expectedCtLen, out errorCode))
            {
                return false;
            }
            if (ciphertext == null || ciphertext.Length != expectedCtLen)
            {
                errorCode = "bad_ciphertext_len";
                return false;
            }
            if (macTag32 == null || macTag32.Length != SyncConstants.Ses1TagBytes)
            {
                errorCode = "bad_mac_len";
                return false;
            }

            // Step 4: Verify HMAC-SHA256 in constant time BEFORE decrypting.
            byte[] macInput = new byte[SyncConstants.Ses1HeaderBytes + ciphertext.Length];
            Buffer.BlockCopy(header52, 0, macInput, 0, SyncConstants.Ses1HeaderBytes);
            Buffer.BlockCopy(ciphertext, 0, macInput, SyncConstants.Ses1HeaderBytes, ciphertext.Length);
            byte[] expectedMac = HmacSha256(macKey, macInput);
            if (!ConstantTimeEquals(expectedMac, macTag32))
            {
                errorCode = "bad_mac";
                return false;
            }

            // Step 5: Verify ±5 minute replay timestamp window.
            long skew = localUtcMs >= timestampEpochMs
                ? localUtcMs - timestampEpochMs
                : timestampEpochMs - localUtcMs;
            if (localUtcMs <= 0L || skew > SyncConstants.ReplayWindowMs)
            {
                errorCode = "time_skew";
                return false;
            }

            // Step 6: Verify nonce not replayed.
            if (replayCache != null && !replayCache.TryAcceptNonce(nonce16, localUtcMs))
            {
                errorCode = "replay_nonce";
                return false;
            }

            // Step 7: Decrypt AES-256-CBC/PKCS7 and strictly decode UTF-8 JSON.
            try
            {
                byte[] plainBytes = DecryptAesCbcPkcs7(encKey, iv16, ciphertext);
                string decoded = StrictUtf8.GetString(plainBytes);
                if (!SyncProtocol.ValidateJsonStructure(decoded))
                {
                    errorCode = "bad_json";
                    return false;
                }
                json = decoded;
                return true;
            }
            catch
            {
                errorCode = "decrypt_failed";
                return false;
            }
        }

        public static bool TryParseAndVerifySes1Packet(
            byte[] frame,
            byte[] encKey,
            byte[] macKey,
            long localUtcMs,
            SyncReplayCache replayCache,
            out SyncMsgType msgType,
            out string json,
            out long timestampEpochMs,
            out string errorCode)
        {
            msgType = SyncMsgType.Error;
            json = null;
            timestampEpochMs = 0L;
            errorCode = "";

            if (frame == null || frame.Length < SyncConstants.Ses1HeaderBytes + SyncConstants.MinSes1CiphertextBytes + SyncConstants.Ses1TagBytes)
            {
                errorCode = "frame_too_short";
                return false;
            }

            byte[] header52 = new byte[SyncConstants.Ses1HeaderBytes];
            Buffer.BlockCopy(frame, 0, header52, 0, SyncConstants.Ses1HeaderBytes);

            int ctLen = frame.Length - SyncConstants.Ses1HeaderBytes - SyncConstants.Ses1TagBytes;
            byte[] ciphertext = new byte[ctLen];
            Buffer.BlockCopy(frame, SyncConstants.Ses1HeaderBytes, ciphertext, 0, ctLen);

            byte[] macTag = new byte[SyncConstants.Ses1TagBytes];
            Buffer.BlockCopy(frame, SyncConstants.Ses1HeaderBytes + ctLen, macTag, 0, SyncConstants.Ses1TagBytes);

            return TryVerifyAndDecryptSes1Frame(
                header52,
                ciphertext,
                macTag,
                encKey,
                macKey,
                localUtcMs,
                replayCache,
                out msgType,
                out json,
                out timestampEpochMs,
                out errorCode);
        }

        public static byte[] BuildUdpPacket(bool isBeaconReply, ushort tcpPort, byte[] beaconNonce8, byte[] macKey)
        {
            if (beaconNonce8 == null || beaconNonce8.Length != 8)
            {
                throw new ArgumentException("beaconNonce8 must be 8 bytes.", "beaconNonce8");
            }
            if (macKey == null || macKey.Length != 32)
            {
                throw new ArgumentException("macKey must be 32 bytes.", "macKey");
            }

            byte[] packet = new byte[SyncConstants.UdpPacketBytes];
            byte[] magic = isBeaconReply ? Seb1Magic : Sep1Magic;
            Buffer.BlockCopy(magic, 0, packet, 0, 4);
            packet[4] = SyncConstants.ProtocolVersion;
            packet[5] = 0x00;
            WriteUInt16BE(packet, 6, isBeaconReply ? tcpPort : (ushort)0);
            Buffer.BlockCopy(beaconNonce8, 0, packet, 8, 8);
            byte[] mac = HmacSha256(macKey, packet, 0, 16);
            Buffer.BlockCopy(mac, 0, packet, 16, 12);
            return packet;
        }

        public static bool TryVerifyUdpPacket(
            byte[] packet,
            byte[] macKey,
            out bool isBeaconReply,
            out ushort tcpPort,
            out byte[] beaconNonce8)
        {
            isBeaconReply = false;
            tcpPort = 0;
            beaconNonce8 = null;

            if (packet == null || packet.Length != SyncConstants.UdpPacketBytes || macKey == null || macKey.Length != 32)
            {
                return false;
            }

            bool isSep = packet[0] == Sep1Magic[0] && packet[1] == Sep1Magic[1]
                && packet[2] == Sep1Magic[2] && packet[3] == Sep1Magic[3];
            bool isSeb = packet[0] == Seb1Magic[0] && packet[1] == Seb1Magic[1]
                && packet[2] == Seb1Magic[2] && packet[3] == Seb1Magic[3];
            if (!isSep && !isSeb)
            {
                return false;
            }
            if (packet[4] != SyncConstants.ProtocolVersion || packet[5] != 0x00)
            {
                return false;
            }

            byte[] mac = HmacSha256(macKey, packet, 0, 16);
            if (!ConstantTimeEquals(mac, 0, packet, 16, 12))
            {
                return false;
            }

            isBeaconReply = isSeb;
            tcpPort = ReadUInt16BE(packet, 6);
            beaconNonce8 = new byte[8];
            Buffer.BlockCopy(packet, 8, beaconNonce8, 0, 8);
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SleepEnforcer
{
    public sealed class SyncPairingClientResult
    {
        public bool Success { get; set; }
        public string ErrorCode { get; set; }
        public string PeerDeviceId { get; set; }
        public string PeerDeviceName { get; set; }
        public int PeerTcpPort { get; set; }
        public byte[] MasterKey { get; set; }
        public StateExchangePayload InitialState { get; set; }
    }

    public sealed class SyncCoordinator : ISyncTransportHost, IDisposable
    {
        private sealed class ActivePairingSession : IDisposable
        {
            public string SessionIdHex;
            public string QrUri;
            public byte[] TempPairKey32;
            public string Pin6;
            public string HostIp;
            public int ListenPort;
            public DateTime ExpiresAtUtc;
            public ECDiffieHellmanCng HostEcdh;
            public byte[] HostPubSec1;
            public byte[] HostNonce16;
            public int FailedAttempts;
            public bool IsLockedOut;
            public bool Disposed;

            public PairingSessionInfo ToInfo()
            {
                return new PairingSessionInfo(
                    SessionIdHex,
                    QrUri,
                    Pin6,
                    HostIp,
                    ListenPort,
                    ExpiresAtUtc,
                    FailedAttempts,
                    IsLockedOut);
            }

            public void Dispose()
            {
                if (Disposed) return;
                Disposed = true;
                if (TempPairKey32 != null)
                {
                    Array.Clear(TempPairKey32, 0, TempPairKey32.Length);
                    TempPairKey32 = null;
                }
                if (HostEcdh != null)
                {
                    try { HostEcdh.Dispose(); } catch { }
                    HostEcdh = null;
                }
            }
        }

        private readonly object _lock = new object();
        private readonly ISyncKeyProtector _keyProtector;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly Func<long> _activeScheduledLockEndMsProvider;
        private readonly TimeZoneInfo _timeZone;
        private readonly bool _allowLoopbackForTest;
        private readonly bool _bindLoopbackOnly;
        private readonly SyncReplayCache _replayCache = new SyncReplayCache();
        private readonly HashSet<string> _seenActivityEventIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> _activityEventQueue = new Queue<string>();

        private AppSettings _settings;
        private byte[] _masterKey;
        private byte[] _encKey;
        private byte[] _macKey;
        private ActivePairingSession _pairingSession;
        private LanSyncTransport _transport;
        private SyncConnectionState _state;
        private string _lastErrorMessage = "";
        private bool _isTimeSkewError;
        private bool _isFirewallHintVisible;
        private bool _tcpBound;
        private bool _udpBound;
        private DateTime _lastPeerContactUtc = DateTime.MinValue;
        private bool _hasPendingLocalPush;
        private Timer _livenessTimer;
        private bool _disposed;

        public event Action<AppSettings, SyncMergeResult> RemoteSettingsApplied;
        public event Action<string, string> LastSyncUtcUpdated;
        public event Action<string, long> RemoteActivityResetReceived;
        public event Action<long, string, string> RemoteLockAlignReceived;
        public event Action RemoteUnpaired;
        public event Action<AppSettings> PairingCompleted;
        public event Action<SyncStatusSnapshot> StatusChanged;

        public bool HasPendingLocalPush
        {
            get
            {
                lock (_lock)
                {
                    return _hasPendingLocalPush;
                }
            }
        }

        public int TcpListenPort
        {
            get { return _transport != null ? _transport.TcpListenPort : 0; }
        }

        public int UdpListenPort
        {
            get { return _transport != null ? _transport.UdpListenPort : 0; }
        }

        public SyncCoordinator(AppSettings initialSettings)
            : this(
                initialSettings,
                new DpapiSyncKeyProtector(),
                null,
                null,
                TimeZoneInfo.Local,
                initialSettings != null ? initialSettings.SyncListenPort : SyncConstants.DefaultTcpPort,
                SyncConstants.DiscoveryUdpPort,
                true,
                false,
                false)
        {
        }

        public SyncCoordinator(
            AppSettings initialSettings,
            ISyncKeyProtector keyProtector,
            Func<DateTime> utcNowProvider,
            Func<long> activeScheduledLockEndMsProvider,
            TimeZoneInfo timeZone,
            int tcpListenPort,
            int udpListenPort,
            bool enableUdpDiscovery,
            bool allowLoopbackForTest,
            bool bindLoopbackOnly)
        {
            _settings = initialSettings != null ? initialSettings.Clone() : new AppSettings();
            _keyProtector = keyProtector ?? new DpapiSyncKeyProtector();
            _utcNowProvider = utcNowProvider ?? delegate { return DateTime.UtcNow; };
            _activeScheduledLockEndMsProvider = activeScheduledLockEndMsProvider ?? delegate { return 0L; };
            _timeZone = timeZone ?? TimeZoneInfo.Local;
            _allowLoopbackForTest = allowLoopbackForTest;
            _bindLoopbackOnly = bindLoopbackOnly;

            LoadMasterKeyFromSettingsLocked();
            _state = _settings.SyncPaired && _masterKey != null
                ? SyncConnectionState.Searching
                : SyncConnectionState.Unpaired;

            _transport = new LanSyncTransport(
                tcpListenPort,
                udpListenPort,
                enableUdpDiscovery,
                allowLoopbackForTest,
                bindLoopbackOnly,
                this);

            _livenessTimer = new Timer(OnLivenessTimerTick, null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Start()
        {
            if (_disposed) return;
            _transport.Start();
            if (_livenessTimer != null)
            {
                _livenessTimer.Change(5000, 5000);
            }
            RaiseStatusChanged();
        }

        public void UpdateSettingsSnapshot(AppSettings updatedSettings)
        {
            if (updatedSettings == null) return;
            lock (_lock)
            {
                _settings = updatedSettings.Clone();
                LoadMasterKeyFromSettingsLocked();
            }
            RaiseStatusChanged();
        }

        public PairingSessionInfo StartPairingSession()
        {
            DateTime nowUtc = _utcNowProvider();
            int listenPort = TcpListenPort > 0 ? TcpListenPort : _settings.SyncListenPort;
            string hostIp = SyncPlatformHelper.GetPrimaryLocalIpv4(_allowLoopbackForTest);
            if (_bindLoopbackOnly)
            {
                hostIp = "127.0.0.1";
            }
            if (string.IsNullOrEmpty(hostIp))
            {
                hostIp = "127.0.0.1";
            }

            ActivePairingSession next = new ActivePairingSession();
            next.SessionIdHex = SyncCrypto.GenerateHexId16();
            next.TempPairKey32 = SyncCrypto.GenerateRandomBytes(32);
            next.Pin6 = SyncCrypto.GeneratePin6();
            next.HostIp = hostIp;
            next.ListenPort = listenPort;
            next.ExpiresAtUtc = nowUtc.AddMinutes(SyncConstants.PairingTtlMinutes);
            next.HostEcdh = SyncCrypto.CreateP256KeyPair();
            next.HostPubSec1 = SyncCrypto.ExportPublicKeySec1(next.HostEcdh);
            next.HostNonce16 = SyncCrypto.GenerateRandomBytes(16);

            long expSec = SyncPlatformHelper.ToEpochMs(next.ExpiresAtUtc) / 1000L;
            SyncQrPayload qr = new SyncQrPayload(hostIp, listenPort, next.SessionIdHex, next.TempPairKey32, expSec);
            next.QrUri = qr.ToUri();

            ActivePairingSession old;
            PairingSessionInfo info;
            lock (_lock)
            {
                old = _pairingSession;
                _pairingSession = next;
                _state = SyncConnectionState.Pairing;
                _lastErrorMessage = "";
                _isTimeSkewError = false;
                info = next.ToInfo();
            }
            if (old != null)
            {
                old.Dispose();
            }
            RaiseStatusChanged();
            return info;
        }

        public void CancelPairingSession()
        {
            DateTime nowUtc = _utcNowProvider();
            ActivePairingSession old;
            lock (_lock)
            {
                old = _pairingSession;
                _pairingSession = null;
                _state = ComputePairedFallbackStateLocked(nowUtc);
            }
            if (old != null)
            {
                old.Dispose();
            }
            RaiseStatusChanged();
        }

        public PairingSessionInfo GetActivePairingSession()
        {
            DateTime nowUtc = _utcNowProvider();
            ActivePairingSession expired = null;
            PairingSessionInfo info = null;
            lock (_lock)
            {
                if (_pairingSession != null)
                {
                    if (nowUtc >= _pairingSession.ExpiresAtUtc || _pairingSession.IsLockedOut)
                    {
                        expired = _pairingSession;
                        _pairingSession = null;
                        if (_state == SyncConnectionState.Pairing)
                        {
                            _state = ComputePairedFallbackStateLocked(nowUtc);
                        }
                    }
                    else
                    {
                        info = _pairingSession.ToInfo();
                    }
                }
            }
            if (expired != null)
            {
                expired.Dispose();
            }
            return info;
        }

        public void EvaluateLiveness()
        {
            bool transitioned = false;
            DateTime nowUtc = _utcNowProvider();
            lock (_lock)
            {
                transitioned = EvaluateLivenessLocked(nowUtc);
            }
            if (transitioned)
            {
                RaiseStatusChanged();
            }
        }

        public SyncStatusSnapshot GetStatusSnapshot()
        {
            PairingSessionInfo pairing = GetActivePairingSession();
            DateTime nowUtc = _utcNowProvider();
            SyncStatusSnapshot snapshot;
            bool transitioned = false;
            lock (_lock)
            {
                transitioned = EvaluateLivenessLocked(nowUtc);
                snapshot = BuildStatusSnapshotLocked(nowUtc, pairing);
            }
            if (transitioned)
            {
                Action<SyncStatusSnapshot> handler = StatusChanged;
                if (handler != null)
                {
                    try { handler(snapshot); } catch { }
                }
            }
            return snapshot;
        }

        public bool NotifyLocalSettingsChanged(AppSettings settings)
        {
            if (settings == null) return false;
            byte[] encKey;
            byte[] macKey;
            AppSettings snapshot;
            long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
            long activeEndMs = SafeGetActiveScheduledLockEndMs();

            lock (_lock)
            {
                _settings = settings.Clone();
                snapshot = _settings.Clone();
                if (!_settings.SyncPaired || _encKey == null || _macKey == null)
                {
                    return false;
                }
                _hasPendingLocalPush = true;
                encKey = (byte[])_encKey.Clone();
                macKey = (byte[])_macKey.Clone();
            }

            StateExchangePayload delta = SyncConflictResolver.BuildStateExchangePayload(snapshot, nowMs, activeEndMs);
            string json = SyncProtocol.SerializeStateExchange(delta);
            byte[] frame = SyncCrypto.BuildSes1Packet(
                SyncMsgType.SyncDelta,
                nowMs,
                SyncCrypto.GenerateRandomBytes(16),
                SyncCrypto.GenerateRandomBytes(16),
                encKey,
                macKey,
                json);

            bool pushed = _transport.TryPushToActivePeer(frame);
            if (pushed)
            {
                lock (_lock)
                {
                    _hasPendingLocalPush = false;
                }
            }
            return pushed;
        }

        public bool NotifyLocalActivityReset(string reason)
        {
            if (!ActivityResetReason.IsValid(reason))
            {
                return false;
            }
            byte[] encKey;
            byte[] macKey;
            string deviceId;
            SyncCategoryFlags flags;
            long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());

            lock (_lock)
            {
                if (!_settings.SyncPaired || !_settings.SyncActivityResetEnabled || _encKey == null || _macKey == null)
                {
                    return false;
                }
                encKey = (byte[])_encKey.Clone();
                macKey = (byte[])_macKey.Clone();
                deviceId = _settings.DeviceId;
                flags = SyncCategoryFlags.FromSettings(_settings);
            }

            ActivityResetPayload payload = new ActivityResetPayload
            {
                DeviceId = deviceId,
                EventId = SyncCrypto.GenerateHexId16(),
                Reason = reason,
                OccurredAtMs = nowMs,
                Flags = flags
            };
            byte[] frame = SyncCrypto.BuildSes1Packet(
                SyncMsgType.ActivityReset,
                nowMs,
                SyncCrypto.GenerateRandomBytes(16),
                SyncCrypto.GenerateRandomBytes(16),
                encKey,
                macKey,
                SyncProtocol.SerializeActivityReset(payload));
            return _transport.TryPushToActivePeer(frame);
        }

        /// <summary>
        /// Broadcasts a scheduled night lock alignment frame to the paired peer.
        /// Never call for TestLock sessions.
        /// </summary>
        public bool NotifyNightLockStateChanged(long activeScheduledLockEndMs, string reminderMessage, string windowRange)
        {
            long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
            if (activeScheduledLockEndMs <= nowMs)
            {
                return false;
            }
            byte[] encKey;
            byte[] macKey;
            string deviceId;
            SyncCategoryFlags flags;

            lock (_lock)
            {
                if (!_settings.SyncPaired || !_settings.SyncNightScheduleEnabled || _encKey == null || _macKey == null)
                {
                    return false;
                }
                encKey = (byte[])_encKey.Clone();
                macKey = (byte[])_macKey.Clone();
                deviceId = _settings.DeviceId;
                flags = SyncCategoryFlags.FromSettings(_settings);
            }

            LockAlignPayload align = new LockAlignPayload
            {
                DeviceId = deviceId,
                ActiveScheduledLockEndMs = Math.Min(activeScheduledLockEndMs, nowMs + SyncConstants.MaxLockAlignMs),
                ReminderMessage = reminderMessage ?? "",
                WindowRange = windowRange ?? "",
                Flags = flags
            };
            byte[] frame = SyncCrypto.BuildSes1Packet(
                SyncMsgType.LockAlign,
                nowMs,
                SyncCrypto.GenerateRandomBytes(16),
                SyncCrypto.GenerateRandomBytes(16),
                encKey,
                macKey,
                SyncProtocol.SerializeLockAlign(align));
            return _transport.TryPushToActivePeer(frame);
        }

        public bool TriggerImmediateSync()
        {
            byte[] encKey;
            byte[] macKey;
            AppSettings snapshot;
            long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
            long activeEndMs = SafeGetActiveScheduledLockEndMs();

            lock (_lock)
            {
                if (!_settings.SyncPaired || _encKey == null || _macKey == null)
                {
                    return false;
                }
                snapshot = _settings.Clone();
                encKey = (byte[])_encKey.Clone();
                macKey = (byte[])_macKey.Clone();
            }

            StateExchangePayload statePayload = SyncConflictResolver.BuildStateExchangePayload(snapshot, nowMs, activeEndMs);
            byte[] frame = SyncCrypto.BuildSes1Packet(
                SyncMsgType.StateExchange,
                nowMs,
                SyncCrypto.GenerateRandomBytes(16),
                SyncCrypto.GenerateRandomBytes(16),
                encKey,
                macKey,
                SyncProtocol.SerializeStateExchange(statePayload));
            return _transport.TryPushToActivePeer(frame);
        }

        public void Unpair()
        {
            byte[] encKey = null;
            byte[] macKey = null;
            string deviceId = "";

            lock (_lock)
            {
                if (_encKey != null && _macKey != null && _settings.SyncPaired)
                {
                    encKey = (byte[])_encKey.Clone();
                    macKey = (byte[])_macKey.Clone();
                    deviceId = _settings.DeviceId;
                }
            }

            if (encKey != null && macKey != null)
            {
                try
                {
                    long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
                    UnpairPayload payload = new UnpairPayload { DeviceId = deviceId, Reason = "user_unpair" };
                    byte[] frame = SyncCrypto.BuildSes1Packet(
                        SyncMsgType.Unpair,
                        nowMs,
                        SyncCrypto.GenerateRandomBytes(16),
                        SyncCrypto.GenerateRandomBytes(16),
                        encKey,
                        macKey,
                        SyncProtocol.SerializeUnpair(payload));
                    _transport.TryPushToActivePeer(frame);
                }
                catch
                {
                }
            }

            ClearPairingStateInternal();
            RaiseStatusChanged();
        }

        public bool TickDeferredSchedule(long nowUtcMs, long localActiveScheduledLockEndMs, out AppSettings updatedSettings)
        {
            updatedSettings = null;
            lock (_lock)
            {
                if (!SyncConflictResolver.ApplyDeferredNightScheduleIfReady(_settings, nowUtcMs, localActiveScheduledLockEndMs))
                {
                    return false;
                }
                updatedSettings = _settings.Clone();
            }
            return true;
        }

        bool ISyncTransportHost.IsPairingSessionActive()
        {
            return GetActivePairingSession() != null;
        }

        bool ISyncTransportHost.TryGetCurrentMacKey(out byte[] macKey)
        {
            macKey = null;
            lock (_lock)
            {
                if (!_settings.SyncPaired || _macKey == null)
                {
                    return false;
                }
                macKey = (byte[])_macKey.Clone();
                return true;
            }
        }

        bool ISyncTransportHost.IsCurrentlyConnectedToPeer()
        {
            if (_transport != null && _transport.HasActivePeerConnection)
            {
                return true;
            }
            DateTime nowUtc = _utcNowProvider();
            lock (_lock)
            {
                return _settings.SyncPaired
                    && _masterKey != null
                    && _state == SyncConnectionState.Connected
                    && IsPeerRecentlyAliveLocked(nowUtc);
            }
        }

        void ISyncTransportHost.OnTransportBindState(bool tcpBound, bool udpBound, int actualTcpPort, int actualUdpPort)
        {
            lock (_lock)
            {
                _tcpBound = tcpBound;
                _udpBound = udpBound;
                _isFirewallHintVisible = !tcpBound || !udpBound;
            }
            RaiseStatusChanged();
        }

        void ISyncTransportHost.HandleIncomingConnection(SyncPeerConnection connection)
        {
            byte[] first4 = new byte[4];
            if (!LanSyncTransport.ReadExact(connection.Stream, first4, 0, 4))
            {
                return;
            }

            if (first4[0] == (byte)'S' && first4[1] == (byte)'E' && first4[2] == (byte)'I' && first4[3] == (byte)'1')
            {
                HandlePairingHandshake(connection, first4);
                return;
            }

            if (first4[0] == (byte)'S' && first4[1] == (byte)'E' && first4[2] == (byte)'S' && first4[3] == (byte)'1')
            {
                HandleAuthenticatedConnection(connection, first4);
            }
        }

        private void HandlePairingHandshake(SyncPeerConnection connection, byte[] magic4)
        {
            byte[] restHeader = new byte[SyncConstants.Sei1HeaderBytes - 4];
            if (!LanSyncTransport.ReadExact(connection.Stream, restHeader, 0, restHeader.Length))
            {
                return;
            }
            byte[] header10 = new byte[SyncConstants.Sei1HeaderBytes];
            Buffer.BlockCopy(magic4, 0, header10, 0, 4);
            Buffer.BlockCopy(restHeader, 0, header10, 4, restHeader.Length);

            SyncSeiType seiType;
            int payloadLen;
            if (!SyncProtocol.TryParseSei1Header(header10, out seiType, out payloadLen) || seiType != SyncSeiType.PairInitReq)
            {
                return;
            }

            byte[] reqBytes = new byte[payloadLen];
            if (!LanSyncTransport.ReadExact(connection.Stream, reqBytes, 0, payloadLen))
            {
                return;
            }

            PairInitReqPayload initReq;
            try
            {
                string reqJson = new UTF8Encoding(false, true).GetString(reqBytes);
                if (!SyncProtocol.TryDeserializePairInitReq(reqJson, out initReq))
                {
                    return;
                }
            }
            catch
            {
                return;
            }

            DateTime nowUtc = _utcNowProvider();
            ActivePairingSession session;
            byte[] pairSecretBytes;
            byte[] hostPubSec1;
            byte[] hostNonce16;
            string sessionIdHex;
            long expiresAtMs;
            byte[] ecdhHash;

            lock (_lock)
            {
                session = _pairingSession;
                if (session == null || session.Disposed || session.IsLockedOut || nowUtc >= session.ExpiresAtUtc)
                {
                    return;
                }
                if (string.Equals(initReq.Mode, "qr", StringComparison.Ordinal))
                {
                    if (!string.Equals(initReq.SessionId, session.SessionIdHex, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    pairSecretBytes = (byte[])session.TempPairKey32.Clone();
                }
                else
                {
                    pairSecretBytes = Encoding.UTF8.GetBytes(session.Pin6);
                }

                try
                {
                    ecdhHash = SyncCrypto.DeriveEcdhHash(session.HostEcdh, initReq.ClientPubSec1);
                }
                catch
                {
                    return;
                }

                sessionIdHex = session.SessionIdHex;
                hostPubSec1 = (byte[])session.HostPubSec1.Clone();
                hostNonce16 = (byte[])session.HostNonce16.Clone();
                expiresAtMs = SyncPlatformHelper.ToEpochMs(session.ExpiresAtUtc);
            }

            byte[] transcriptHash = SyncCrypto.ComputeTranscriptHash(sessionIdHex, hostPubSec1, initReq.ClientPubSec1);
            byte[] pairBaseKey = SyncCrypto.DerivePairBaseKey(ecdhHash, pairSecretBytes, transcriptHash);
            byte[] pairEncKey = SyncCrypto.DeriveEncKey(pairBaseKey);
            byte[] pairMacKey = SyncCrypto.DeriveMacKey(pairBaseKey);

            PairInitRespPayload initResp = new PairInitRespPayload
            {
                Version = SyncConstants.ProtocolVersion,
                SessionId = sessionIdHex,
                ExpiresAtMs = expiresAtMs,
                HostPubSec1 = hostPubSec1,
                HostNonce = hostNonce16
            };
            byte[] respPacket = SyncProtocol.BuildSei1Packet(SyncSeiType.PairInitResp, SyncProtocol.SerializePairInitResp(initResp));
            if (!connection.TryWriteFrame(respPacket))
            {
                return;
            }

            // Read SES1 PairRequest encrypted with pairEncKey/pairMacKey
            byte[] sesHeader = new byte[SyncConstants.Ses1HeaderBytes];
            if (!LanSyncTransport.ReadExact(connection.Stream, sesHeader, 0, SyncConstants.Ses1HeaderBytes))
            {
                return;
            }

            SyncMsgType msgType;
            long tsMs;
            byte[] nonce16;
            byte[] iv16;
            int ctLen;
            string err;
            if (!SyncCrypto.TryParseSes1Header(sesHeader, out msgType, out tsMs, out nonce16, out iv16, out ctLen, out err)
                || msgType != SyncMsgType.PairRequest)
            {
                return;
            }

            byte[] ct = new byte[ctLen];
            byte[] tag = new byte[SyncConstants.Ses1TagBytes];
            if (!LanSyncTransport.ReadExact(connection.Stream, ct, 0, ctLen)
                || !LanSyncTransport.ReadExact(connection.Stream, tag, 0, SyncConstants.Ses1TagBytes))
            {
                return;
            }

            long verifyNowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
            string pairReqJson;
            if (!SyncCrypto.TryVerifyAndDecryptSes1Frame(
                sesHeader,
                ct,
                tag,
                pairEncKey,
                pairMacKey,
                verifyNowMs,
                _replayCache,
                out msgType,
                out pairReqJson,
                out tsMs,
                out err))
            {
                if (string.Equals(err, "bad_mac", StringComparison.Ordinal))
                {
                    RecordPairingFailure(session);
                }
                else if (string.Equals(err, "time_skew", StringComparison.Ordinal))
                {
                    SetTimeSkewError();
                }
                return;
            }

            PairRequestPayload pairReq;
            if (!SyncProtocol.TryDeserializePairRequest(pairReqJson, out pairReq))
            {
                RecordPairingFailure(session);
                return;
            }

            byte[] masterKey = SyncCrypto.DeriveMasterKey(ecdhHash, pairBaseKey, hostNonce16, initReq.ClientNonce);
            string protectedKey = _keyProtector.Protect(masterKey);
            AppSettings updatedSettings;
            byte[] encKey;
            byte[] macKey;
            ActivePairingSession toDispose = null;

            lock (_lock)
            {
                if (!ReferenceEquals(_pairingSession, session) || session.Disposed || session.IsLockedOut)
                {
                    return;
                }
                _pairingSession = null;
                toDispose = session;

                _masterKey = masterKey;
                _encKey = SyncCrypto.DeriveEncKey(masterKey);
                _macKey = SyncCrypto.DeriveMacKey(masterKey);
                encKey = (byte[])_encKey.Clone();
                macKey = (byte[])_macKey.Clone();

                _settings.SyncPaired = true;
                _settings.SyncPeerDeviceId = pairReq.DeviceId;
                _settings.SyncPeerDeviceName = pairReq.DeviceName;
                _settings.SyncPeerLastIp = connection.RemoteIp.ToString();
                _settings.SyncPeerLastPort = SyncConstants.DefaultTcpPort;
                _settings.SyncPairedKeyProtected = protectedKey;
                _settings.Sanitize();

                _state = SyncConnectionState.Connected;
                _lastPeerContactUtc = SyncPlatformHelper.FromEpochMs(verifyNowMs);
                _lastErrorMessage = "";
                _isTimeSkewError = false;
                _isFirewallHintVisible = false;
                updatedSettings = _settings.Clone();
            }

            if (toDispose != null)
            {
                toDispose.Dispose();
            }

            PairResponsePayload pairResp = new PairResponsePayload
            {
                Accepted = true,
                DeviceId = updatedSettings.DeviceId,
                DeviceName = updatedSettings.DeviceName,
                Platform = "windows",
                TcpPort = TcpListenPort > 0 ? TcpListenPort : updatedSettings.SyncListenPort,
                Flags = SyncCategoryFlags.FromSettings(updatedSettings)
            };
            byte[] pairRespFrame = SyncCrypto.BuildSes1Packet(
                SyncMsgType.PairResponse,
                verifyNowMs,
                SyncCrypto.GenerateRandomBytes(16),
                SyncCrypto.GenerateRandomBytes(16),
                pairEncKey,
                pairMacKey,
                SyncProtocol.SerializePairResponse(pairResp));
            if (!connection.TryWriteFrame(pairRespFrame))
            {
                return;
            }

            lock (_lock)
            {
                _lastPeerContactUtc = _utcNowProvider();
                _state = SyncConnectionState.Connected;
            }

            _transport.SetActivePeerConnection(connection);
            Action<AppSettings> pairedHandler = PairingCompleted;
            if (pairedHandler != null)
            {
                pairedHandler(updatedSettings);
            }
            RaiseStatusChanged();

            // Optionally push initial StateExchange encrypted with permanent masterKey (compat with C# clients).
            try
            {
                long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
                StateExchangePayload initState = SyncConflictResolver.BuildStateExchangePayload(
                    updatedSettings,
                    nowMs,
                    SafeGetActiveScheduledLockEndMs());
                byte[] initStateFrame = SyncCrypto.BuildSes1Packet(
                    SyncMsgType.StateExchange,
                    nowMs,
                    SyncCrypto.GenerateRandomBytes(16),
                    SyncCrypto.GenerateRandomBytes(16),
                    encKey,
                    macKey,
                    SyncProtocol.SerializeStateExchange(initState));
                connection.TryWriteFrame(initStateFrame);
            }
            catch
            {
            }

            // Continue listening for authenticated SES1 frames on this socket.
            connection.SetReadTimeout(SyncConstants.PersistentIdleTimeoutMs);
            ReadAuthenticatedLoop(connection, null, true);
        }

        private void RecordPairingFailure(ActivePairingSession session)
        {
            DateTime nowUtc = _utcNowProvider();
            ActivePairingSession toDispose = null;
            lock (_lock)
            {
                if (!ReferenceEquals(_pairingSession, session) || session.Disposed)
                {
                    return;
                }
                session.FailedAttempts++;
                if (session.FailedAttempts >= SyncConstants.MaxPairingFailures)
                {
                    session.IsLockedOut = true;
                    _pairingSession = null;
                    toDispose = session;
                    _lastErrorMessage = "配對碼錯誤次數過多（已達 5 次上限），請重新產生配對碼";
                    _state = ComputePairedFallbackStateLocked(nowUtc);
                }
            }
            if (toDispose != null)
            {
                toDispose.Dispose();
            }
            RaiseStatusChanged();
        }

        private void HandleAuthenticatedConnection(SyncPeerConnection connection, byte[] magic4)
        {
            byte[] restHeader = new byte[SyncConstants.Ses1HeaderBytes - 4];
            if (!LanSyncTransport.ReadExact(connection.Stream, restHeader, 0, restHeader.Length))
            {
                return;
            }
            byte[] firstHeader = new byte[SyncConstants.Ses1HeaderBytes];
            Buffer.BlockCopy(magic4, 0, firstHeader, 0, 4);
            Buffer.BlockCopy(restHeader, 0, firstHeader, 4, restHeader.Length);

            ReadAuthenticatedLoop(connection, firstHeader, false);
        }

        private void ReadAuthenticatedLoop(SyncPeerConnection connection, byte[] firstHeader, bool alreadyRegistered)
        {
            byte[] pendingHeader = firstHeader;
            bool registered = alreadyRegistered;

            while (!_disposed && connection.IsConnected)
            {
                byte[] header52 = pendingHeader;
                pendingHeader = null;
                if (header52 == null)
                {
                    header52 = new byte[SyncConstants.Ses1HeaderBytes];
                    if (!LanSyncTransport.ReadExact(connection.Stream, header52, 0, SyncConstants.Ses1HeaderBytes))
                    {
                        break;
                    }
                }

                SyncMsgType msgType;
                long tsMs;
                byte[] nonce16;
                byte[] iv16;
                int ctLen;
                string err;
                if (!SyncCrypto.TryParseSes1Header(header52, out msgType, out tsMs, out nonce16, out iv16, out ctLen, out err))
                {
                    break;
                }

                byte[] ct = new byte[ctLen];
                byte[] tag = new byte[SyncConstants.Ses1TagBytes];
                if (!LanSyncTransport.ReadExact(connection.Stream, ct, 0, ctLen)
                    || !LanSyncTransport.ReadExact(connection.Stream, tag, 0, SyncConstants.Ses1TagBytes))
                {
                    break;
                }

                byte[] encKey;
                byte[] macKey;
                lock (_lock)
                {
                    if (!_settings.SyncPaired || _encKey == null || _macKey == null)
                    {
                        break;
                    }
                    encKey = (byte[])_encKey.Clone();
                    macKey = (byte[])_macKey.Clone();
                }

                long nowMs = SyncPlatformHelper.ToEpochMs(_utcNowProvider());
                string json;
                if (!SyncCrypto.TryVerifyAndDecryptSes1Frame(
                    header52,
                    ct,
                    tag,
                    encKey,
                    macKey,
                    nowMs,
                    _replayCache,
                    out msgType,
                    out json,
                    out tsMs,
                    out err))
                {
                    if (string.Equals(err, "time_skew", StringComparison.Ordinal))
                    {
                        SetTimeSkewError();
                    }
                    if (!registered)
                    {
                        break;
                    }
                    continue;
                }

                bool shouldRaiseStatus = false;
                if (!registered)
                {
                    registered = true;
                    _transport.SetActivePeerConnection(connection);
                    connection.SetReadTimeout(SyncConstants.PersistentIdleTimeoutMs);
                    shouldRaiseStatus = true;
                }
                DateTime contactUtc = SyncPlatformHelper.FromEpochMs(nowMs);
                lock (_lock)
                {
                    _lastPeerContactUtc = contactUtc;
                    if (_state != SyncConnectionState.Connected)
                    {
                        shouldRaiseStatus = true;
                    }
                    _settings.SyncPeerLastIp = connection.RemoteIp.ToString();
                    _state = SyncConnectionState.Connected;
                    _lastErrorMessage = "";
                    _isTimeSkewError = false;
                    _isFirewallHintVisible = false;
                }
                if (shouldRaiseStatus)
                {
                    RaiseStatusChanged();
                }

                if (!DispatchAuthenticatedMessage(connection, msgType, json, encKey, macKey, nowMs))
                {
                    break;
                }
            }

            if (registered)
            {
                // Short-lived peer sockets close right after reading a response;
                // never flip _state to Offline on EOF. Liveness uses the 45s contact window.
                _transport.ClearActivePeerConnectionIfSame(connection);
            }
        }

        private bool DispatchAuthenticatedMessage(
            SyncPeerConnection connection,
            SyncMsgType msgType,
            string json,
            byte[] encKey,
            byte[] macKey,
            long nowMs)
        {
            switch (msgType)
            {
                case SyncMsgType.StateExchange:
                case SyncMsgType.SyncDelta:
                    {
                        StateExchangePayload incoming;
                        if (!SyncProtocol.TryDeserializeStateExchange(json, out incoming))
                        {
                            return true;
                        }

                        AppSettings updated;
                        SyncMergeResult merge;
                        long activeEndMs = SafeGetActiveScheduledLockEndMs();
                        DateTime contactUtc = SyncPlatformHelper.FromEpochMs(nowMs);
                        lock (_lock)
                        {
                            if (!string.IsNullOrEmpty(_settings.SyncPeerDeviceId)
                                && !string.Equals(_settings.SyncPeerDeviceId, incoming.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                            _lastPeerContactUtc = contactUtc;
                            _state = SyncConnectionState.Connected;
                            _lastErrorMessage = "";
                            _isTimeSkewError = false;
                            _isFirewallHintVisible = false;
                            merge = SyncConflictResolver.ApplyRemoteState(_settings, incoming, nowMs, activeEndMs, true, _timeZone);
                            updated = _settings.Clone();
                        }

                        long replyAlignEndMs = merge.NightLockAlignEndMsToSend > nowMs
                            ? Math.Min(merge.NightLockAlignEndMsToSend, nowMs + SyncConstants.MaxLockAlignMs)
                            : (activeEndMs > nowMs ? Math.Min(activeEndMs, nowMs + SyncConstants.MaxLockAlignMs) : 0L);

                        StateExchangePayload hostState = SyncConflictResolver.BuildStateExchangePayload(
                            updated,
                            nowMs,
                            replyAlignEndMs,
                            merge.RejectedNightLockActive);
                        bool wroteReply = connection.TryWriteFrame(SyncCrypto.BuildSes1Packet(
                            SyncMsgType.StateExchange,
                            nowMs,
                            SyncCrypto.GenerateRandomBytes(16),
                            SyncCrypto.GenerateRandomBytes(16),
                            encKey,
                            macKey,
                            SyncProtocol.SerializeStateExchange(hostState)));
                        if (wroteReply)
                        {
                            lock (_lock)
                            {
                                _hasPendingLocalPush = false;
                            }
                        }

                        if (merge.SettingsChanged)
                        {
                            Action<AppSettings, SyncMergeResult> applied = RemoteSettingsApplied;
                            if (applied != null) applied(updated, merge);
                        }
                        else
                        {
                            Action<string, string> lastSyncHandler = LastSyncUtcUpdated;
                            if (lastSyncHandler != null) lastSyncHandler(updated.LastSyncUtc, updated.SyncPeerLastIp);
                        }
                        if (merge.EffectiveAlignedLockEndMs > nowMs)
                        {
                            Action<long, string, string> lockAlign = RemoteLockAlignReceived;
                            if (lockAlign != null) lockAlign(merge.EffectiveAlignedLockEndMs, updated.ReminderMessage, updated.FormatWindowRange());
                        }
                        RaiseStatusChanged();
                        return true;
                    }

                case SyncMsgType.SyncAck:
                    {
                        SyncAckPayload ack;
                        if (!SyncProtocol.TryDeserializeSyncAck(json, out ack))
                        {
                            return true;
                        }
                        long effectiveAligned = 0L;
                        AppSettings snapshot;
                        lock (_lock)
                        {
                            _settings.LastSyncUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(nowMs);
                            _state = SyncConnectionState.Connected;
                            if (ack.ActiveScheduledLockEndMs > nowMs && _settings.SyncNightScheduleEnabled)
                            {
                                LockAlignPayload temp = new LockAlignPayload
                                {
                                    DeviceId = ack.DeviceId,
                                    ActiveScheduledLockEndMs = ack.ActiveScheduledLockEndMs,
                                    Flags = new SyncCategoryFlags(true, false, false, false)
                                };
                                effectiveAligned = SyncConflictResolver.ApplyIncomingLockAlign(
                                    _settings,
                                    temp,
                                    nowMs,
                                    SafeGetActiveScheduledLockEndMs());
                            }
                            snapshot = _settings.Clone();
                        }
                        if (effectiveAligned > nowMs)
                        {
                            Action<long, string, string> handler = RemoteLockAlignReceived;
                            if (handler != null) handler(effectiveAligned, snapshot.ReminderMessage, snapshot.FormatWindowRange());
                        }
                        RaiseStatusChanged();
                        return true;
                    }

                case SyncMsgType.ActivityReset:
                    {
                        ActivityResetPayload payload;
                        if (!SyncProtocol.TryDeserializeActivityReset(json, out payload))
                        {
                            return true;
                        }
                        bool accepted;
                        lock (_lock)
                        {
                            accepted = SyncConflictResolver.ShouldAcceptRemoteActivityReset(_settings, payload, nowMs)
                                && TryRecordActivityEventIdLocked(payload.EventId);
                        }
                        if (accepted)
                        {
                            Action<string, long> handler = RemoteActivityResetReceived;
                            if (handler != null) handler(payload.Reason, payload.OccurredAtMs);
                        }
                        return true;
                    }

                case SyncMsgType.LockAlign:
                    {
                        LockAlignPayload align;
                        if (!SyncProtocol.TryDeserializeLockAlign(json, out align))
                        {
                            return true;
                        }
                        long effective;
                        lock (_lock)
                        {
                            if (!string.IsNullOrEmpty(_settings.SyncPeerDeviceId)
                                && !string.Equals(_settings.SyncPeerDeviceId, align.DeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                            effective = SyncConflictResolver.ApplyIncomingLockAlign(
                                _settings,
                                align,
                                nowMs,
                                SafeGetActiveScheduledLockEndMs());
                        }
                        if (effective > nowMs)
                        {
                            Action<long, string, string> handler = RemoteLockAlignReceived;
                            if (handler != null) handler(effective, align.ReminderMessage, align.WindowRange);
                        }
                        return true;
                    }

                case SyncMsgType.Unpair:
                    {
                        UnpairPayload unpair;
                        if (SyncProtocol.TryDeserializeUnpair(json, out unpair))
                        {
                            ClearPairingStateInternal();
                            Action handler = RemoteUnpaired;
                            if (handler != null) handler();
                            RaiseStatusChanged();
                            return false;
                        }
                        return true;
                    }

                case SyncMsgType.Ping:
                    {
                        connection.TryWriteFrame(SyncCrypto.BuildSes1Packet(
                            SyncMsgType.Pong,
                            nowMs,
                            SyncCrypto.GenerateRandomBytes(16),
                            SyncCrypto.GenerateRandomBytes(16),
                            encKey,
                            macKey,
                            SyncProtocol.SerializeEmptyObject()));
                        return true;
                    }

                default:
                    return true;
            }
        }

        private bool TryRecordActivityEventIdLocked(string eventId)
        {
            if (string.IsNullOrEmpty(eventId) || _seenActivityEventIds.Contains(eventId))
            {
                return false;
            }
            while (_activityEventQueue.Count >= 256)
            {
                string old = _activityEventQueue.Dequeue();
                _seenActivityEventIds.Remove(old);
            }
            _seenActivityEventIds.Add(eventId);
            _activityEventQueue.Enqueue(eventId);
            return true;
        }

        private void ClearPairingStateInternal()
        {
            ActivePairingSession session;
            lock (_lock)
            {
                session = _pairingSession;
                _pairingSession = null;
                if (_masterKey != null) Array.Clear(_masterKey, 0, _masterKey.Length);
                if (_encKey != null) Array.Clear(_encKey, 0, _encKey.Length);
                if (_macKey != null) Array.Clear(_macKey, 0, _macKey.Length);
                _masterKey = null;
                _encKey = null;
                _macKey = null;
                _settings.SyncPaired = false;
                _settings.SyncPeerDeviceId = "";
                _settings.SyncPeerDeviceName = "";
                _settings.SyncPeerLastIp = "";
                _settings.SyncPairedKeyProtected = "";
                _settings.LastSyncUtc = "";
                _replayCache.Clear();
                _seenActivityEventIds.Clear();
                _activityEventQueue.Clear();
                _lastPeerContactUtc = DateTime.MinValue;
                _hasPendingLocalPush = false;
                _state = SyncConnectionState.Unpaired;
                _lastErrorMessage = "";
                _isTimeSkewError = false;
            }
            if (session != null)
            {
                session.Dispose();
            }
        }

        private void SetTimeSkewError()
        {
            lock (_lock)
            {
                _isTimeSkewError = true;
                _lastErrorMessage = SyncConstants.TimeSkewErrorMessage;
                _state = SyncConnectionState.Error;
            }
            RaiseStatusChanged();
        }

        private void LoadMasterKeyFromSettingsLocked()
        {
            if (!_settings.SyncPaired || string.IsNullOrWhiteSpace(_settings.SyncPairedKeyProtected))
            {
                _masterKey = null;
                _encKey = null;
                _macKey = null;
                return;
            }

            byte[] key;
            if (_keyProtector.TryUnprotect(_settings.SyncPairedKeyProtected, out key))
            {
                _masterKey = key;
                _encKey = SyncCrypto.DeriveEncKey(key);
                _macKey = SyncCrypto.DeriveMacKey(key);
            }
            else
            {
                _masterKey = null;
                _encKey = null;
                _macKey = null;
            }
        }

        private long SafeGetActiveScheduledLockEndMs()
        {
            try
            {
                return _activeScheduledLockEndMsProvider();
            }
            catch
            {
                return 0L;
            }
        }

        private bool IsPeerRecentlyAliveLocked(DateTime nowUtc)
        {
            if (_lastPeerContactUtc == DateTime.MinValue)
            {
                return false;
            }
            return (nowUtc - _lastPeerContactUtc).TotalMilliseconds <= SyncConstants.PeerLivenessTimeoutMs;
        }

        private SyncConnectionState ComputePairedFallbackStateLocked(DateTime nowUtc)
        {
            if (!_settings.SyncPaired || _masterKey == null)
            {
                return SyncConnectionState.Unpaired;
            }
            if (IsPeerRecentlyAliveLocked(nowUtc))
            {
                return SyncConnectionState.Connected;
            }
            return _lastPeerContactUtc == DateTime.MinValue
                ? SyncConnectionState.Searching
                : SyncConnectionState.Offline;
        }

        private bool EvaluateLivenessLocked(DateTime nowUtc)
        {
            if (!_disposed && _settings.SyncPaired && _masterKey != null && _state == SyncConnectionState.Connected)
            {
                if (!IsPeerRecentlyAliveLocked(nowUtc))
                {
                    _state = SyncConnectionState.Offline;
                    return true;
                }
            }
            return false;
        }

        private SyncStatusSnapshot BuildStatusSnapshotLocked(DateTime nowUtc, PairingSessionInfo pairing)
        {
            string localIp = _bindLoopbackOnly ? "127.0.0.1" : SyncPlatformHelper.GetPrimaryLocalIpv4(_allowLoopbackForTest);
            bool timedOutAfterPairing = _settings.SyncPaired && _masterKey != null
                && (_state == SyncConnectionState.Offline
                    || (_state == SyncConnectionState.Searching && _lastPeerContactUtc != DateTime.MinValue && !IsPeerRecentlyAliveLocked(nowUtc)));
            bool firewallHint = !_udpBound || !_tcpBound || timedOutAfterPairing;

            return new SyncStatusSnapshot(
                _state,
                _settings.SyncPaired && _masterKey != null,
                _settings.SyncPeerDeviceId,
                _settings.SyncPeerDeviceName,
                _settings.SyncPeerLastIp,
                localIp,
                TcpListenPort > 0 ? TcpListenPort : _settings.SyncListenPort,
                _settings.LastSyncUtc,
                _lastErrorMessage,
                _isTimeSkewError,
                firewallHint || _isFirewallHintVisible,
                pairing);
        }

        private void OnLivenessTimerTick(object state)
        {
            if (_disposed) return;
            try
            {
                EvaluateLiveness();
            }
            catch
            {
            }
        }

        private void RaiseStatusChanged()
        {
            Action<SyncStatusSnapshot> handler = StatusChanged;
            if (handler != null)
            {
                try { handler(GetStatusSnapshot()); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Timer timer = _livenessTimer;
            _livenessTimer = null;
            if (timer != null)
            {
                try { timer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
                try { timer.Dispose(); } catch { }
            }
            ActivePairingSession session;
            lock (_lock)
            {
                session = _pairingSession;
                _pairingSession = null;
            }
            if (session != null)
            {
                session.Dispose();
            }
            if (_transport != null)
            {
                _transport.Dispose();
            }
        }

        /// <summary>
        /// Performs the client side of the SEI1 + SES1 ECDH pairing handshake.
        /// Used for end-to-end protocol testing over loopback without requiring Android hardware.
        /// </summary>
        public static SyncPairingClientResult RunPairingClient(
            string hostIp,
            int port,
            string mode,
            string sessionIdHex,
            byte[] pairSecretBytes,
            string clientDeviceId,
            string clientDeviceName,
            string clientPlatform,
            SyncCategoryFlags flags,
            long nowUtcMs,
            bool allowLoopbackForTest)
        {
            SyncPairingClientResult res = new SyncPairingClientResult();
            IPAddress ip;
            if (!IPAddress.TryParse(hostIp, out ip) || !SyncPlatformHelper.IsAllowedPeerAddress(ip, allowLoopbackForTest))
            {
                res.ErrorCode = "disallowed_ip";
                return res;
            }

            using (ECDiffieHellmanCng clientEcdh = SyncCrypto.CreateP256KeyPair())
            using (TcpClient tcp = new TcpClient())
            {
                tcp.ReceiveTimeout = SyncConstants.SocketTimeoutMs;
                tcp.SendTimeout = SyncConstants.SocketTimeoutMs;
                tcp.Connect(ip, port);

                using (NetworkStream stream = tcp.GetStream())
                {
                    byte[] clientPubSec1 = SyncCrypto.ExportPublicKeySec1(clientEcdh);
                    byte[] clientNonce16 = SyncCrypto.GenerateRandomBytes(16);

                    PairInitReqPayload initReq = new PairInitReqPayload
                    {
                        Version = 1,
                        Mode = mode,
                        SessionId = sessionIdHex ?? "",
                        ClientPubSec1 = clientPubSec1,
                        ClientNonce = clientNonce16
                    };
                    byte[] initReqPacket = SyncProtocol.BuildSei1Packet(SyncSeiType.PairInitReq, SyncProtocol.SerializePairInitReq(initReq));
                    stream.Write(initReqPacket, 0, initReqPacket.Length);
                    stream.Flush();

                    byte[] respHeader = new byte[SyncConstants.Sei1HeaderBytes];
                    if (!LanSyncTransport.ReadExact(stream, respHeader, 0, respHeader.Length))
                    {
                        res.ErrorCode = "init_resp_closed";
                        return res;
                    }
                    SyncSeiType respType;
                    int respLen;
                    if (!SyncProtocol.TryParseSei1Header(respHeader, out respType, out respLen) || respType != SyncSeiType.PairInitResp)
                    {
                        res.ErrorCode = "bad_init_resp_header";
                        return res;
                    }
                    byte[] respBytes = new byte[respLen];
                    if (!LanSyncTransport.ReadExact(stream, respBytes, 0, respLen))
                    {
                        res.ErrorCode = "init_resp_truncated";
                        return res;
                    }

                    PairInitRespPayload initResp;
                    if (!SyncProtocol.TryDeserializePairInitResp(Encoding.UTF8.GetString(respBytes), out initResp))
                    {
                        res.ErrorCode = "bad_init_resp_json";
                        return res;
                    }

                    byte[] ecdhHash = SyncCrypto.DeriveEcdhHash(clientEcdh, initResp.HostPubSec1);
                    byte[] transcriptHash = SyncCrypto.ComputeTranscriptHash(initResp.SessionId, initResp.HostPubSec1, clientPubSec1);
                    byte[] pairBaseKey = SyncCrypto.DerivePairBaseKey(ecdhHash, pairSecretBytes, transcriptHash);
                    byte[] pairEncKey = SyncCrypto.DeriveEncKey(pairBaseKey);
                    byte[] pairMacKey = SyncCrypto.DeriveMacKey(pairBaseKey);

                    PairRequestPayload pairReq = new PairRequestPayload
                    {
                        DeviceId = clientDeviceId,
                        DeviceName = clientDeviceName,
                        Platform = clientPlatform,
                        Flags = flags ?? new SyncCategoryFlags()
                    };
                    byte[] pairReqFrame = SyncCrypto.BuildSes1Packet(
                        SyncMsgType.PairRequest,
                        nowUtcMs,
                        SyncCrypto.GenerateRandomBytes(16),
                        SyncCrypto.GenerateRandomBytes(16),
                        pairEncKey,
                        pairMacKey,
                        SyncProtocol.SerializePairRequest(pairReq));
                    stream.Write(pairReqFrame, 0, pairReqFrame.Length);
                    stream.Flush();

                    byte[] pairRespHeader = new byte[SyncConstants.Ses1HeaderBytes];
                    if (!LanSyncTransport.ReadExact(stream, pairRespHeader, 0, pairRespHeader.Length))
                    {
                        res.ErrorCode = "pair_resp_closed";
                        return res;
                    }
                    SyncMsgType msgType;
                    long tsMs;
                    byte[] nonce16;
                    byte[] iv16;
                    int ctLen;
                    string err;
                    if (!SyncCrypto.TryParseSes1Header(pairRespHeader, out msgType, out tsMs, out nonce16, out iv16, out ctLen, out err)
                        || msgType != SyncMsgType.PairResponse)
                    {
                        res.ErrorCode = "bad_pair_resp_header";
                        return res;
                    }
                    byte[] ct = new byte[ctLen];
                    byte[] tag = new byte[SyncConstants.Ses1TagBytes];
                    if (!LanSyncTransport.ReadExact(stream, ct, 0, ctLen) || !LanSyncTransport.ReadExact(stream, tag, 0, tag.Length))
                    {
                        res.ErrorCode = "pair_resp_truncated";
                        return res;
                    }

                    string pairRespJson;
                    if (!SyncCrypto.TryVerifyAndDecryptSes1Frame(
                        pairRespHeader, ct, tag, pairEncKey, pairMacKey, nowUtcMs, null, out msgType, out pairRespJson, out tsMs, out err))
                    {
                        res.ErrorCode = err;
                        return res;
                    }

                    PairResponsePayload pairResp;
                    if (!SyncProtocol.TryDeserializePairResponse(pairRespJson, out pairResp) || !pairResp.Accepted)
                    {
                        res.ErrorCode = "pair_rejected";
                        return res;
                    }

                    byte[] masterKey = SyncCrypto.DeriveMasterKey(ecdhHash, pairBaseKey, initResp.HostNonce, clientNonce16);
                    byte[] encKey = SyncCrypto.DeriveEncKey(masterKey);
                    byte[] macKey = SyncCrypto.DeriveMacKey(masterKey);

                    // Read initial StateExchange pushed by host.
                    byte[] stateHeader = new byte[SyncConstants.Ses1HeaderBytes];
                    if (LanSyncTransport.ReadExact(stream, stateHeader, 0, stateHeader.Length))
                    {
                        if (SyncCrypto.TryParseSes1Header(stateHeader, out msgType, out tsMs, out nonce16, out iv16, out ctLen, out err)
                            && msgType == SyncMsgType.StateExchange)
                        {
                            byte[] sct = new byte[ctLen];
                            byte[] stag = new byte[SyncConstants.Ses1TagBytes];
                            if (LanSyncTransport.ReadExact(stream, sct, 0, ctLen) && LanSyncTransport.ReadExact(stream, stag, 0, stag.Length))
                            {
                                string sjson;
                                if (SyncCrypto.TryVerifyAndDecryptSes1Frame(
                                    stateHeader, sct, stag, encKey, macKey, nowUtcMs, null, out msgType, out sjson, out tsMs, out err))
                                {
                                    StateExchangePayload initial;
                                    if (SyncProtocol.TryDeserializeStateExchange(sjson, out initial))
                                    {
                                        res.InitialState = initial;
                                    }
                                }
                            }
                        }
                    }

                    res.Success = true;
                    res.PeerDeviceId = pairResp.DeviceId;
                    res.PeerDeviceName = pairResp.DeviceName;
                    res.PeerTcpPort = pairResp.TcpPort;
                    res.MasterKey = masterKey;
                    return res;
                }
            }
        }
    }
}

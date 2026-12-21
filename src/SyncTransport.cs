using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SleepEnforcer
{
    public sealed class SyncPeerConnection : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private bool _disposed;

        public IPAddress RemoteIp { get; private set; }
        public NetworkStream Stream { get { return _stream; } }
        public bool IsConnected { get { return !_disposed && _client != null && _client.Connected; } }

        public SyncPeerConnection(TcpClient client, IPAddress remoteIp)
        {
            _client = client;
            _stream = client.GetStream();
            RemoteIp = remoteIp;
        }

        public void SetReadTimeout(int timeoutMs)
        {
            try
            {
                _client.ReceiveTimeout = timeoutMs;
                _stream.ReadTimeout = timeoutMs;
            }
            catch
            {
            }
        }

        public void SetWriteTimeout(int timeoutMs)
        {
            try
            {
                _client.SendTimeout = timeoutMs;
                _stream.WriteTimeout = timeoutMs;
            }
            catch
            {
            }
        }

        public bool TryWriteFrame(byte[] frame)
        {
            if (_disposed || frame == null || frame.Length == 0)
            {
                return false;
            }
            lock (_writeLock)
            {
                if (_disposed)
                {
                    return false;
                }
                try
                {
                    _stream.Write(frame, 0, frame.Length);
                    _stream.Flush();
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            lock (_writeLock)
            {
                if (_disposed) return;
                _disposed = true;
            }
            try { _stream.Close(); } catch { }
            try { _client.Close(); } catch { }
        }
    }

    public interface ISyncTransportHost
    {
        bool IsPairingSessionActive();
        bool TryGetCurrentMacKey(out byte[] macKey);
        bool IsCurrentlyConnectedToPeer();
        void HandleIncomingConnection(SyncPeerConnection connection);
        void OnTransportBindState(bool tcpBound, bool udpBound, int actualTcpPort, int actualUdpPort);
    }

    public sealed class LanSyncTransport : IDisposable
    {
        private const int SioUdpConnReset = -1744830452;

        private readonly int _requestedTcpPort;
        private readonly int _requestedUdpPort;
        private readonly bool _enableUdpDiscovery;
        private readonly bool _allowLoopbackForTest;
        private readonly bool _bindLoopbackOnly;
        private readonly ISyncTransportHost _host;

        private readonly object _stateLock = new object();
        private TcpListener _tcpListener;
        private UdpClient _udpClient;
        private Thread _acceptThread;
        private Thread _udpRecvThread;
        private Thread _beaconThread;
        private volatile bool _running;
        private int _activeConnections;
        private SyncPeerConnection _activePeerConnection;

        public int TcpListenPort { get; private set; }
        public int UdpListenPort { get; private set; }
        public bool IsTcpBound { get; private set; }
        public bool IsUdpBound { get; private set; }
        public bool AllowLoopbackForTest { get { return _allowLoopbackForTest; } }

        public LanSyncTransport(
            int requestedTcpPort,
            int requestedUdpPort,
            bool enableUdpDiscovery,
            bool allowLoopbackForTest,
            bool bindLoopbackOnly,
            ISyncTransportHost host)
        {
            _requestedTcpPort = requestedTcpPort;
            _requestedUdpPort = requestedUdpPort;
            _enableUdpDiscovery = enableUdpDiscovery;
            _allowLoopbackForTest = allowLoopbackForTest;
            _bindLoopbackOnly = bindLoopbackOnly;
            _host = host;
        }

        public void Start()
        {
            if (_running)
            {
                return;
            }
            _running = true;

            IPAddress bindAddr = _bindLoopbackOnly ? IPAddress.Loopback : IPAddress.Any;
            StartTcpListener(bindAddr);
            if (_enableUdpDiscovery)
            {
                StartUdpDiscovery(bindAddr);
            }

            if (_host != null)
            {
                _host.OnTransportBindState(IsTcpBound, IsUdpBound, TcpListenPort, UdpListenPort);
            }
        }

        private void StartTcpListener(IPAddress bindAddr)
        {
            int[] portsToTry = _requestedTcpPort > 0
                ? new int[] { _requestedTcpPort, 0 }
                : new int[] { 0 };

            for (int i = 0; i < portsToTry.Length; i++)
            {
                TcpListener listener = null;
                try
                {
                    listener = new TcpListener(bindAddr, portsToTry[i]);
                    listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
                    listener.Start(SyncConstants.MaxConcurrentConnections);
                    TcpListenPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                    _tcpListener = listener;
                    IsTcpBound = true;
                    break;
                }
                catch
                {
                    if (listener != null)
                    {
                        try { listener.Stop(); } catch { }
                    }
                }
            }

            if (IsTcpBound)
            {
                _acceptThread = new Thread(AcceptLoop);
                _acceptThread.IsBackground = true;
                _acceptThread.Name = "SleepEnforcer-SyncTcpAccept";
                _acceptThread.Start();
            }
        }

        private void StartUdpDiscovery(IPAddress bindAddr)
        {
            try
            {
                UdpClient udp = new UdpClient(AddressFamily.InterNetwork);
                udp.EnableBroadcast = true;
                try
                {
                    udp.Client.IOControl((IOControlCode)SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
                }
                catch
                {
                }
                udp.Client.Bind(new IPEndPoint(bindAddr, _requestedUdpPort));
                UdpListenPort = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
                _udpClient = udp;
                IsUdpBound = true;

                _udpRecvThread = new Thread(UdpReceiveLoop);
                _udpRecvThread.IsBackground = true;
                _udpRecvThread.Name = "SleepEnforcer-SyncUdpRecv";
                _udpRecvThread.Start();

                if (!_bindLoopbackOnly)
                {
                    _beaconThread = new Thread(BeaconLoop);
                    _beaconThread.IsBackground = true;
                    _beaconThread.Name = "SleepEnforcer-SyncUdpBeacon";
                    _beaconThread.Start();
                }
            }
            catch
            {
                IsUdpBound = false;
                UdpListenPort = 0;
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    TcpListener listener = _tcpListener;
                    if (listener == null) break;
                    client = listener.AcceptTcpClient();
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                    continue;
                }

                IPAddress remoteIp = null;
                try
                {
                    IPEndPoint ep = client.Client.RemoteEndPoint as IPEndPoint;
                    if (ep != null)
                    {
                        remoteIp = SyncPlatformHelper.ExtractIpv4OrNull(ep.Address);
                    }
                }
                catch
                {
                }

                if (remoteIp == null || !SyncPlatformHelper.IsAllowedPeerAddress(remoteIp, _allowLoopbackForTest))
                {
                    try { client.Close(); } catch { }
                    continue;
                }

                if (Interlocked.Increment(ref _activeConnections) > SyncConstants.MaxConcurrentConnections)
                {
                    Interlocked.Decrement(ref _activeConnections);
                    try { client.Close(); } catch { }
                    continue;
                }

                SyncPeerConnection conn = new SyncPeerConnection(client, remoteIp);
                conn.SetReadTimeout(SyncConstants.SocketTimeoutMs);
                conn.SetWriteTimeout(SyncConstants.SocketTimeoutMs);

                ThreadPool.QueueUserWorkItem(HandleClientWorker, conn);
            }
        }

        private void HandleClientWorker(object state)
        {
            SyncPeerConnection conn = (SyncPeerConnection)state;
            try
            {
                if (_host != null)
                {
                    _host.HandleIncomingConnection(conn);
                }
            }
            catch
            {
            }
            finally
            {
                ClearActivePeerConnectionIfSame(conn);
                conn.Dispose();
                Interlocked.Decrement(ref _activeConnections);
            }
        }

        private void UdpReceiveLoop()
        {
            while (_running)
            {
                try
                {
                    UdpClient udp = _udpClient;
                    if (udp == null) break;

                    IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    byte[] datagram = udp.Receive(ref sender);
                    if (datagram == null || datagram.Length != SyncConstants.UdpPacketBytes)
                    {
                        continue;
                    }
                    if (!SyncPlatformHelper.IsAllowedPeerAddress(sender.Address, _allowLoopbackForTest))
                    {
                        continue;
                    }

                    byte[] macKey;
                    if (_host == null || !_host.TryGetCurrentMacKey(out macKey))
                    {
                        continue;
                    }

                    bool isBeaconReply;
                    ushort ignoredPort;
                    byte[] ignoredNonce;
                    if (!SyncCrypto.TryVerifyUdpPacket(datagram, macKey, out isBeaconReply, out ignoredPort, out ignoredNonce))
                    {
                        continue;
                    }

                    if (!isBeaconReply && IsTcpBound && TcpListenPort > 0)
                    {
                        byte[] reply = SyncCrypto.BuildUdpPacket(
                            true,
                            (ushort)TcpListenPort,
                            SyncCrypto.GenerateRandomBytes(8),
                            macKey);
                        udp.Send(reply, reply.Length, sender);
                    }
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                }
            }
        }

        private void BeaconLoop()
        {
            while (_running)
            {
                try
                {
                    for (int i = 0; i < 30 && _running; i++)
                    {
                        Thread.Sleep(SyncConstants.BeaconIntervalMs / 30);
                    }
                    if (!_running) break;

                    UdpClient udp = _udpClient;
                    if (udp == null || !IsTcpBound || TcpListenPort <= 0 || _host == null)
                    {
                        continue;
                    }
                    if (_host.IsCurrentlyConnectedToPeer())
                    {
                        continue;
                    }

                    byte[] macKey;
                    if (!_host.TryGetCurrentMacKey(out macKey))
                    {
                        continue;
                    }

                    List<IPAddress> broadcasts = SyncPlatformHelper.GetLocalSubnetBroadcastAddresses();
                    if (broadcasts.Count == 0)
                    {
                        continue;
                    }

                    byte[] beacon = SyncCrypto.BuildUdpPacket(
                        true,
                        (ushort)TcpListenPort,
                        SyncCrypto.GenerateRandomBytes(8),
                        macKey);

                    for (int i = 0; i < broadcasts.Count; i++)
                    {
                        try
                        {
                            udp.Send(beacon, beacon.Length, new IPEndPoint(broadcasts[i], _requestedUdpPort));
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        public void SetActivePeerConnection(SyncPeerConnection conn)
        {
            SyncPeerConnection old = null;
            lock (_stateLock)
            {
                if (!ReferenceEquals(_activePeerConnection, conn))
                {
                    old = _activePeerConnection;
                    _activePeerConnection = conn;
                }
            }
            if (old != null)
            {
                old.Dispose();
            }
        }

        public void ClearActivePeerConnectionIfSame(SyncPeerConnection conn)
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activePeerConnection, conn))
                {
                    _activePeerConnection = null;
                }
            }
        }

        public bool HasActivePeerConnection
        {
            get
            {
                lock (_stateLock)
                {
                    return _activePeerConnection != null && _activePeerConnection.IsConnected;
                }
            }
        }

        public bool TryPushToActivePeer(byte[] frame)
        {
            SyncPeerConnection conn;
            lock (_stateLock)
            {
                conn = _activePeerConnection;
            }
            if (conn == null || !conn.IsConnected)
            {
                return false;
            }
            if (conn.TryWriteFrame(frame))
            {
                return true;
            }
            ClearActivePeerConnectionIfSame(conn);
            conn.Dispose();
            return false;
        }

        public bool SendFrameOneShot(string ipStr, int port, byte[] frame, int timeoutMs)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(ipStr, out ip) || !SyncPlatformHelper.IsAllowedPeerAddress(ip, _allowLoopbackForTest))
            {
                return false;
            }
            if (port < AppSettings.MinSyncPort || port > AppSettings.MaxSyncPort || frame == null)
            {
                return false;
            }
            using (TcpClient client = new TcpClient())
            {
                client.SendTimeout = timeoutMs;
                client.ReceiveTimeout = timeoutMs;
                IAsyncResult ar = client.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    return false;
                }
                client.EndConnect(ar);
                using (NetworkStream stream = client.GetStream())
                {
                    stream.WriteTimeout = timeoutMs;
                    stream.Write(frame, 0, frame.Length);
                    stream.Flush();
                }
                return true;
            }
        }

        public static bool ReadExact(NetworkStream stream, byte[] buffer, int offset, int count)
        {
            int readTotal = 0;
            while (readTotal < count)
            {
                int n;
                try
                {
                    n = stream.Read(buffer, offset + readTotal, count - readTotal);
                }
                catch
                {
                    return false;
                }
                if (n <= 0)
                {
                    return false;
                }
                readTotal += n;
            }
            return true;
        }

        public static bool SendUdpProbeAndWaitReply(
            IPAddress target,
            int udpPort,
            byte[] macKey,
            int timeoutMs,
            bool allowLoopbackForTest,
            out IPAddress responderIp,
            out int responderTcpPort)
        {
            responderIp = null;
            responderTcpPort = 0;
            using (UdpClient client = new UdpClient(AddressFamily.InterNetwork))
            {
                client.EnableBroadcast = true;
                client.Client.ReceiveTimeout = timeoutMs;
                byte[] probe = SyncCrypto.BuildUdpPacket(false, 0, SyncCrypto.GenerateRandomBytes(8), macKey);
                client.Send(probe, probe.Length, new IPEndPoint(target, udpPort));

                DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (DateTime.UtcNow < deadline)
                {
                    int remain = (int)Math.Max(50, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    client.Client.ReceiveTimeout = remain;
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] reply;
                    try
                    {
                        reply = client.Receive(ref from);
                    }
                    catch (SocketException)
                    {
                        break;
                    }
                    if (!SyncPlatformHelper.IsAllowedPeerAddress(from.Address, allowLoopbackForTest))
                    {
                        continue;
                    }
                    bool isBeacon;
                    ushort port;
                    byte[] nonce;
                    if (SyncCrypto.TryVerifyUdpPacket(reply, macKey, out isBeacon, out port, out nonce) && isBeacon && port > 0)
                    {
                        responderIp = from.Address;
                        responderTcpPort = port;
                        return true;
                    }
                }
            }
            return false;
        }

        public void Dispose()
        {
            _running = false;
            SyncPeerConnection active;
            lock (_stateLock)
            {
                active = _activePeerConnection;
                _activePeerConnection = null;
            }
            if (active != null)
            {
                active.Dispose();
            }

            if (_tcpListener != null)
            {
                try { _tcpListener.Stop(); } catch { }
                _tcpListener = null;
            }
            if (_udpClient != null)
            {
                try { _udpClient.Close(); } catch { }
                _udpClient = null;
            }

            JoinThreadSafely(_acceptThread, 500);
            JoinThreadSafely(_udpRecvThread, 500);
            JoinThreadSafely(_beaconThread, 500);
        }

        private static void JoinThreadSafely(Thread t, int timeoutMs)
        {
            if (t != null && t.IsAlive && !ReferenceEquals(t, Thread.CurrentThread))
            {
                try { t.Join(timeoutMs); } catch { }
            }
        }
    }
}

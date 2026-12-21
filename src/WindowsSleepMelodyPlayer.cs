using System;
using System.IO;
using System.Media;
using System.Threading;

namespace SleepEnforcer
{
    /// <summary>
    /// Playback abstraction for offline bedtime reminder melodies.
    /// </summary>
    public interface ISleepMelodyPlayer : IDisposable
    {
        bool IsPlaying { get; }
        event Action<bool> PlaybackStateChanged;
        void Play(MelodyKind kind, int volumePercent);
        void Stop();
    }

    /// <summary>
    /// Thread-safe offline melody player backed by <see cref="SoundPlayer"/> and an in-memory WAV stream.
    /// Uses generation tokens to guarantee immediate cancellation and race-free resource cleanup.
    /// </summary>
    public sealed class WindowsSleepMelodyPlayer : ISleepMelodyPlayer
    {
        private readonly object _syncRoot = new object();
        private int _playbackGeneration;
        private SoundPlayer _activeSoundPlayer;
        private MemoryStream _activeStream;
        private bool _isPlaying;
        private bool _disposed;

        public event Action<bool> PlaybackStateChanged;

        public bool IsPlaying
        {
            get
            {
                lock (_syncRoot)
                {
                    return _isPlaying;
                }
            }
        }

        public void Play(MelodyKind kind, int volumePercent)
        {
            int myGen;
            bool shouldRaisePlaying = false;
            SoundPlayer previousPlayer = null;

            lock (_syncRoot)
            {
                if (_disposed)
                {
                    return;
                }

                _playbackGeneration++;
                myGen = _playbackGeneration;
                previousPlayer = _activeSoundPlayer;

                if (!_isPlaying)
                {
                    _isPlaying = true;
                    shouldRaisePlaying = true;
                }
            }

            if (previousPlayer != null)
            {
                SafeStopPlayer(previousPlayer);
            }

            if (shouldRaisePlaying)
            {
                RaisePlaybackStateChanged(true);
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                PlayWorker(myGen, kind, volumePercent);
            });
        }

        public void Stop()
        {
            SoundPlayer playerToStop = null;
            bool shouldRaiseStopped = false;

            lock (_syncRoot)
            {
                _playbackGeneration++;
                playerToStop = _activeSoundPlayer;

                if (_isPlaying)
                {
                    _isPlaying = false;
                    shouldRaiseStopped = true;
                }
            }

            if (playerToStop != null)
            {
                SafeStopPlayer(playerToStop);
            }

            if (shouldRaiseStopped)
            {
                RaisePlaybackStateChanged(false);
            }
        }

        public void Dispose()
        {
            SoundPlayer playerToStop = null;
            bool shouldRaiseStopped = false;

            lock (_syncRoot)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _playbackGeneration++;
                playerToStop = _activeSoundPlayer;

                if (_isPlaying)
                {
                    _isPlaying = false;
                    shouldRaiseStopped = true;
                }
            }

            if (playerToStop != null)
            {
                SafeStopPlayer(playerToStop);
            }

            if (shouldRaiseStopped)
            {
                RaisePlaybackStateChanged(false);
            }
        }

        private void PlayWorker(int myGen, MelodyKind kind, int volumePercent)
        {
            MemoryStream localStream = null;
            SoundPlayer localPlayer = null;
            bool shouldRaiseStopped = false;

            try
            {
                byte[] wav = SleepMelodySynthesizer.BuildWavBytes(kind, volumePercent);

                lock (_syncRoot)
                {
                    if (_disposed || myGen != _playbackGeneration)
                    {
                        return;
                    }

                    localStream = new MemoryStream(wav, false);
                    localPlayer = new SoundPlayer(localStream);
                    _activeStream = localStream;
                    _activeSoundPlayer = localPlayer;
                }

                localPlayer.PlaySync();
            }
            catch
            {
                // Audio failures must never crash the daemon.
            }
            finally
            {
                lock (_syncRoot)
                {
                    if (object.ReferenceEquals(_activeSoundPlayer, localPlayer))
                    {
                        _activeSoundPlayer = null;
                    }

                    if (object.ReferenceEquals(_activeStream, localStream))
                    {
                        _activeStream = null;
                    }

                    if (myGen == _playbackGeneration && _isPlaying)
                    {
                        _isPlaying = false;
                        shouldRaiseStopped = true;
                    }
                }

                SafeDisposePlayer(localPlayer);
                SafeDisposeStream(localStream);

                if (shouldRaiseStopped)
                {
                    RaisePlaybackStateChanged(false);
                }
            }
        }

        private void RaisePlaybackStateChanged(bool isPlaying)
        {
            Action<bool> handler = PlaybackStateChanged;
            if (handler != null)
            {
                try
                {
                    handler(isPlaying);
                }
                catch
                {
                }
            }
        }

        private static void SafeStopPlayer(SoundPlayer player)
        {
            try
            {
                player.Stop();
            }
            catch
            {
            }
        }

        private static void SafeDisposePlayer(SoundPlayer player)
        {
            if (player == null)
            {
                return;
            }

            try
            {
                player.Dispose();
            }
            catch
            {
            }
        }

        private static void SafeDisposeStream(MemoryStream stream)
        {
            if (stream == null)
            {
                return;
            }

            try
            {
                stream.Dispose();
            }
            catch
            {
            }
        }
    }
}

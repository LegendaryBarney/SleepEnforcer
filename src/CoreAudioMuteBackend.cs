using System;
using System.Runtime.InteropServices;

namespace SleepEnforcer
{
    /// <summary>
    /// Abstraction over system master audio mute control for testability.
    /// </summary>
    public interface ISystemAudioMuteBackend
    {
        bool TryGetMasterMute(out bool isMuted);
        bool TrySetMasterMute(bool mute);
    }

    /// <summary>
    /// Pure .NET Framework 4.x Core Audio COM Interop backend for reading/writing
    /// the Windows default render endpoint master mute state with zero external DLLs.
    /// </summary>
    public sealed class CoreAudioMuteBackend : ISystemAudioMuteBackend
    {
        private const int DataFlowRender = 0;
        private const int RoleConsole = 0;
        private const int RoleMultimedia = 1;
        private const uint ClsCtxAll = 23;

        private static readonly Guid IidAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        public bool TryGetMasterMute(out bool isMuted)
        {
            isMuted = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioEndpointVolume endpointVolume = null;

            try
            {
                if (!TryAcquireEndpointVolume(out enumerator, out device, out endpointVolume))
                {
                    return false;
                }

                bool muted;
                int hr = endpointVolume.GetMute(out muted);
                if (hr != 0)
                {
                    return false;
                }

                isMuted = muted;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeReleaseComObject(endpointVolume);
                SafeReleaseComObject(device);
                SafeReleaseComObject(enumerator);
            }
        }

        public bool TrySetMasterMute(bool mute)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioEndpointVolume endpointVolume = null;

            try
            {
                if (!TryAcquireEndpointVolume(out enumerator, out device, out endpointVolume))
                {
                    return false;
                }

                Guid eventContext = Guid.Empty;
                int hr = endpointVolume.SetMute(mute, ref eventContext);
                return hr == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeReleaseComObject(endpointVolume);
                SafeReleaseComObject(device);
                SafeReleaseComObject(enumerator);
            }
        }

        private static bool TryAcquireEndpointVolume(
            out IMMDeviceEnumerator enumerator,
            out IMMDevice device,
            out IAudioEndpointVolume endpointVolume)
        {
            enumerator = null;
            device = null;
            endpointVolume = null;

            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

            int hr = enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out device);
            if (hr != 0 || device == null)
            {
                SafeReleaseComObject(device);
                device = null;

                hr = enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleConsole, out device);
                if (hr != 0 || device == null)
                {
                    return false;
                }
            }

            Guid iid = IidAudioEndpointVolume;
            object rawInterface;
            hr = device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out rawInterface);
            if (hr != 0 || rawInterface == null)
            {
                SafeReleaseComObject(rawInterface);
                return false;
            }

            endpointVolume = rawInterface as IAudioEndpointVolume;
            if (endpointVolume == null)
            {
                SafeReleaseComObject(rawInterface);
                return false;
            }

            return true;
        }

        private static void SafeReleaseComObject(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try
                {
                    Marshal.ReleaseComObject(comObj);
                }
                catch
                {
                }
            }
        }

        [ComImport]
        [Guid("BCDE0395-E52F-467A-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);

            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(
                ref Guid iid,
                uint dwClsCtx,
                IntPtr pActivationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            // Slot 3
            [PreserveSig]
            int RegisterControlChangeNotify(IntPtr pNotify);

            // Slot 4
            [PreserveSig]
            int UnregisterControlChangeNotify(IntPtr pNotify);

            // Slot 5
            [PreserveSig]
            int GetChannelCount(out uint pnChannelCount);

            // Slot 6
            [PreserveSig]
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);

            // Slot 7
            [PreserveSig]
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);

            // Slot 8
            [PreserveSig]
            int GetMasterVolumeLevel(out float pfLevelDB);

            // Slot 9
            [PreserveSig]
            int GetMasterVolumeLevelScalar(out float pfLevel);

            // Slot 10
            [PreserveSig]
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);

            // Slot 11
            [PreserveSig]
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);

            // Slot 12
            [PreserveSig]
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);

            // Slot 13
            [PreserveSig]
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);

            // Slot 14
            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);

            // Slot 15
            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }
    }
}

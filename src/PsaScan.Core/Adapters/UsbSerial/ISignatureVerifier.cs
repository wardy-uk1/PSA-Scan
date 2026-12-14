using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PsaScan.Core.Adapters.UsbSerial;

/// <summary>Result of checking a file's code signature. SignerSubject is the signing certificate's subject.</summary>
public sealed record SignatureCheck(bool Valid, string? SignerSubject, string? Error);

/// <summary>Checks the code signature of a downloaded file before it is run.</summary>
public interface ISignatureVerifier
{
    SignatureCheck Verify(string filePath);
}

/// <summary>
/// Windows Authenticode check: WinVerifyTrust (WINTRUST_ACTION_GENERIC_VERIFY_V2, no UI) decides validity —
/// a signature that chains to a trusted root and matches the file's contents. Revocation checking is off so
/// it works offline / behind proxies. The signer subject comes from the file's embedded signing certificate.
/// Off Windows it always reports invalid.
/// </summary>
public sealed class AuthenticodeVerifier : ISignatureVerifier
{
    public SignatureCheck Verify(string filePath)
    {
        if (!OperatingSystem.IsWindows()) return new SignatureCheck(false, null, "not Windows");

        try
        {
            var status = WinTrust.VerifyFile(filePath);
            if (status != 0)
                return new SignatureCheck(false, null, $"WinVerifyTrust returned 0x{status:X8}");

            string subject;
            try
            {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile has no replacement for reading an Authenticode signer.
                using var cert = X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
                subject = cert.Subject;
            }
            catch (CryptographicException e)
            {
                return new SignatureCheck(false, null, e.Message);
            }

            return new SignatureCheck(true, subject, null);
        }
        catch (Exception e)
        {
            return new SignatureCheck(false, null, e.Message);
        }
    }

    [SupportedOSPlatform("windows")]
    private static class WinTrust
    {
        private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_NONE = 0;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1;
        private const uint WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_REVOCATION_CHECK_NONE = 0x10;
        private static readonly IntPtr InvalidHandleValue = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

        /// <summary>Returns 0 when the file's Authenticode signature is valid and trusted.</summary>
        public static int VerifyFile(string path)
        {
            var pathPtr = Marshal.StringToHGlobalUni(path);
            var fileInfoPtr = IntPtr.Zero;
            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = pathPtr,
                };
                fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_NONE,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = fileInfoPtr,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    dwProvFlags = WTD_REVOCATION_CHECK_NONE,
                };

                var action = GenericVerifyV2;
                var result = WinVerifyTrust(InvalidHandleValue, ref action, ref data);

                // Always release the state WinVerifyTrust allocated.
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust(InvalidHandleValue, ref action, ref data);

                return result;
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
                Marshal.FreeHGlobal(pathPtr);
            }
        }
    }
}

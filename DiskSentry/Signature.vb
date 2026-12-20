Option Strict On

Imports System.Runtime.InteropServices
Imports System.Security.Cryptography.X509Certificates

Namespace DiskSentry

    ''' <summary>Checks Authenticode signatures (WinVerifyTrust), used before DiskSentry runs a downloaded debugger file.</summary>
    Public Module Signature

        <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
        Private Structure WINTRUST_FILE_INFO
            Public cbStruct As Integer
            Public pcwszFilePath As String
            Public hFile As IntPtr
            Public pgKnownSubject As IntPtr
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure WINTRUST_DATA
            Public cbStruct As Integer
            Public pPolicyCallbackData As IntPtr
            Public pSIPClientData As IntPtr
            Public dwUIChoice As Integer
            Public fdwRevocationChecks As Integer
            Public dwUnionChoice As Integer
            Public pFile As IntPtr
            Public dwStateAction As Integer
            Public hWVTStateData As IntPtr
            Public pwszURLReference As IntPtr
            Public dwProvFlags As Integer
            Public dwUIContext As Integer
            Public pSignatureSettings As IntPtr
        End Structure

        <DllImport("wintrust.dll", CharSet:=CharSet.Unicode)>
        Private Function WinVerifyTrust(hwnd As IntPtr, ByRef pgActionID As Guid, ByRef pWVTData As WINTRUST_DATA) As Integer
        End Function

        Private ReadOnly GenericVerifyV2 As New Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE")

        Private Const WTD_UI_NONE As Integer = 2
        Private Const WTD_REVOKE_NONE As Integer = 0
        Private Const WTD_CHOICE_FILE As Integer = 1
        Private Const WTD_STATEACTION_VERIFY As Integer = 1
        Private Const WTD_STATEACTION_CLOSE As Integer = 2
        Private Const WTD_CACHE_ONLY_URL_RETRIEVAL As Integer = &H1000

        ''' <summary>True when the file has a valid Authenticode signature (embedded or from a Windows catalog).</summary>
        Public Function IsValid(path As String) As Boolean
            Dim fileInfo As New WINTRUST_FILE_INFO With {.cbStruct = Marshal.SizeOf(GetType(WINTRUST_FILE_INFO)), .pcwszFilePath = path}
            Dim pFile As IntPtr = Marshal.AllocHGlobal(fileInfo.cbStruct)
            Try
                Marshal.StructureToPtr(fileInfo, pFile, False)
                Dim data As New WINTRUST_DATA With {
                    .cbStruct = Marshal.SizeOf(GetType(WINTRUST_DATA)), .dwUIChoice = WTD_UI_NONE, .fdwRevocationChecks = WTD_REVOKE_NONE,
                    .dwUnionChoice = WTD_CHOICE_FILE, .pFile = pFile, .dwStateAction = WTD_STATEACTION_VERIFY, .dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL}
                Dim action As Guid = GenericVerifyV2
                Dim result As Integer = WinVerifyTrust(New IntPtr(-1), action, data)
                data.dwStateAction = WTD_STATEACTION_CLOSE
                WinVerifyTrust(New IntPtr(-1), action, data)
                Return result = 0
            Catch ex As Exception
                Log.Write("Signature check failed for " & path, ex)
                Return False
            Finally
                Marshal.DestroyStructure(Of WINTRUST_FILE_INFO)(pFile)
                Marshal.FreeHGlobal(pFile)
            End Try
        End Function

        ''' <summary>The signer's organization ("Microsoft Corporation"), or "" when the file has no embedded signature.</summary>
        Public Function Signer(path As String) As String
            Try
#Disable Warning SYSLIB0057
                Dim cert As New X509Certificate2(X509Certificate.CreateFromSignedFile(path))
#Enable Warning SYSLIB0057
                Return cert.GetNameInfo(X509NameType.SimpleName, False) & "|" & cert.Subject
            Catch
                Return ""
            End Try
        End Function

        ''' <summary>True when the file carries its own signature (Windows' own files are usually signed through catalogs instead).</summary>
        Public Function HasEmbeddedSignature(path As String) As Boolean
            Return Signer(path) <> ""
        End Function

        ''' <summary>The publisher of a validly signed file ("Microsoft Corporation"), or "" when it isn't validly signed.</summary>
        Public Function Publisher(path As String) As String
            Dim s As String = Signer(path)
            If s = "" OrElse Not IsValid(path) Then Return ""
            Dim bar As Integer = s.IndexOf("|"c)
            Dim org As String = ProgramRules.OrganizationOf(If(bar >= 0, s.Substring(bar + 1), s))
            Return If(org <> "", org, If(bar > 0, s.Substring(0, bar), ""))
        End Function

        ''' <summary>A valid signature whose signer is Microsoft.</summary>
        Public Function IsMicrosoftSigned(path As String) As Boolean
            If Not IsValid(path) Then Return False
            Dim s As String = Signer(path)
            Return s.Contains("O=Microsoft Corporation") OrElse s.StartsWith("Microsoft ", StringComparison.Ordinal)
        End Function
    End Module
End Namespace

Option Strict Off

Imports System.IO
Imports System.Reflection
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography

Namespace DiskSentry

    ''' <summary>
    ''' Makes sure TraceEvent's native KernelTraceControl.dll can be found - and that it is the genuine file.
    ''' TraceEvent looks for it in an "amd64" folder next to the program. The DLL is embedded in this program
    ''' (see the .vbproj) and copied there when it is first needed. A file that is already there must have the same
    ''' SHA-256 as the embedded one, otherwise it is replaced: a planted DLL would run with administrator rights.
    ''' </summary>
    Public Module NativeLoader

        Private Declare Unicode Function LoadLibraryW Lib "kernel32" (lpFileName As String) As IntPtr

        Private _ready As Boolean

        Private Function Sha256Hex(bytes As Byte()) As String
            Using sha = SHA256.Create()
                Return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()
            End Using
        End Function

        Public Sub EnsureKernelTraceControl()
            If _ready Then Return

            Dim exeDir As String = Path.GetDirectoryName(Environment.ProcessPath)
            Dim arch As String = If(Environment.Is64BitProcess, "amd64", "x86")
            Dim targetDir As String = Path.Combine(exeDir, arch)
            Dim target As String = Path.Combine(targetDir, "KernelTraceControl.dll")

            Using res As Stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("KernelTraceControl.dll")
                If res IsNot Nothing Then
                    Dim ms As New MemoryStream()
                    res.CopyTo(ms)
                    Dim bytes As Byte() = ms.ToArray()

                    If File.Exists(target) AndAlso Sha256Hex(File.ReadAllBytes(target)) <> Sha256Hex(bytes) Then
                        Log.Write("KernelTraceControl.dll next to the program differs from the embedded one; replacing it")
                        File.Delete(target)
                    End If
                    If Not File.Exists(target) Then
                        Directory.CreateDirectory(targetDir)
                        File.WriteAllBytes(target, bytes)
                        Log.Write("Extracted KernelTraceControl.dll to " & target)
                    End If
                Else
                    If Not File.Exists(target) Then
                        Throw New FileNotFoundException(
                            "KernelTraceControl.dll was not found. Copy it from the NuGet package " &
                            "(microsoft.diagnostics.tracing.traceevent\build\native\amd64) to: " & target)
                    End If
                    ' not embedded, so it cannot be compared: only accept a file signed by Microsoft
                    If Not Signature.IsMicrosoftSigned(target) Then
                        Throw New InvalidOperationException(target & " does not have a valid Microsoft signature, so it was not loaded.")
                    End If
                End If
            End Using

            ' load it by full path now, so later lookups by name find the loaded module
            If LoadLibraryW(target) = IntPtr.Zero Then
                Throw New InvalidOperationException("Could not load " & target & " (Windows error " & Marshal.GetLastWin32Error() & ")")
            End If
            _ready = True
        End Sub
    End Module
End Namespace

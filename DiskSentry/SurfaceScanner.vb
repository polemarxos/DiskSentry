Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Threading.Tasks
Imports Microsoft.Win32.SafeHandles

Namespace DiskSentry

    ''' <summary>
    ''' Read-only surface scan: reads the whole physical disk in 4 MB blocks (bypassing the cache), times every block and
    ''' re-reads failing blocks in 64 KB pieces to pin down unreadable areas. It never writes anything.
    ''' </summary>
    Public Module SurfaceScanner

        Private Const GENERIC_READ As UInteger = &H80000000UI
        Private Const FILE_SHARE_READ As UInteger = 1
        Private Const FILE_SHARE_WRITE As UInteger = 2
        Private Const OPEN_EXISTING As UInteger = 3
        Private Const FILE_FLAG_NO_BUFFERING As UInteger = &H20000000UI
        Private Const IOCTL_DISK_GET_LENGTH_INFO As UInteger = &H7405CUI

        <DllImport("kernel32.dll", SetLastError:=True, CharSet:=CharSet.Unicode)>
        Private Function CreateFile(name As String, access As UInteger, share As UInteger, sa As IntPtr, disp As UInteger, flags As UInteger, tmpl As IntPtr) As SafeFileHandle
        End Function

        <DllImport("kernel32.dll", SetLastError:=True)>
        Private Function DeviceIoControl(h As SafeFileHandle, code As UInteger, inBuf As IntPtr, inSize As Integer, ByRef outBuf As Long, outSize As Integer, ByRef returned As Integer, ov As IntPtr) As Boolean
        End Function

        <DllImport("kernel32.dll", SetLastError:=True)>
        Private Function SetFilePointerEx(h As SafeFileHandle, distance As Long, ByRef newPos As Long, method As Integer) As Boolean
        End Function

        <DllImport("kernel32.dll", SetLastError:=True)>
        Private Function ReadFile(h As SafeFileHandle, buf As IntPtr, toRead As Integer, ByRef read As Integer, ov As IntPtr) As Boolean
        End Function

        Public Const BlockSize As Integer = 4 * 1024 * 1024
        Private Const SmallBlock As Integer = 64 * 1024

        ''' <param name="progress">(bytes read so far, total, current MB/s)</param>
        Public Function Run(diskNumber As Integer, progress As Action(Of Long, Long, Double), ct As CancellationToken) As SurfaceScanResult
            Dim res As New SurfaceScanResult()
            Using h = CreateFile("\\.\PhysicalDrive" & diskNumber, GENERIC_READ, FILE_SHARE_READ Or FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING, IntPtr.Zero)
                If h.IsInvalid Then Throw New ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not open disk " & diskNumber)
                Dim length As Long = 0, ret As Integer = 0
                If Not DeviceIoControl(h, IOCTL_DISK_GET_LENGTH_INFO, IntPtr.Zero, 0, length, 8, ret, IntPtr.Zero) OrElse length <= 0 Then
                    Throw New ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not read the size of disk " & diskNumber)
                End If
                res.TotalBytes = length
                ' unbuffered reads need a sector-aligned buffer
                Dim raw As IntPtr = Marshal.AllocHGlobal(BlockSize + 4096)
                Dim buf As New IntPtr((raw.ToInt64() + 4095) And Not 4095L)
                Try
                    Dim total = System.Diagnostics.Stopwatch.StartNew()
                    Dim pos As Long = 0
                    Dim lastReport As Long = 0
                    While pos < length
                        If ct.IsCancellationRequested Then res.Cancelled = True : Exit While
                        Dim want As Integer = CInt(Math.Min(BlockSize, length - pos))
                        want -= want Mod 512
                        If want <= 0 Then Exit While
                        Dim sw = System.Diagnostics.Stopwatch.StartNew()
                        Dim ok As Boolean = ReadAt(h, pos, buf, want)
                        sw.Stop()
                        If ok Then
                            res.Count(sw.Elapsed.TotalMilliseconds)
                        Else
                            ' find the unreadable pieces inside this block
                            Dim p As Long = pos
                            While p < pos + want AndAlso Not ct.IsCancellationRequested
                                Dim n As Integer = CInt(Math.Min(SmallBlock, pos + want - p))
                                If Not ReadAt(h, p, buf, n) Then res.BadBlocks.Add(p)
                                p += n
                            End While
                            If res.BadBlocks.Count > 1000 Then Exit While       ' the disk is clearly failing; reading on only stresses it
                        End If
                        pos += want
                        res.BytesRead = pos
                        If total.ElapsedMilliseconds - lastReport > 500 Then
                            lastReport = total.ElapsedMilliseconds
                            progress?.Invoke(pos, length, pos / 1048576.0 / Math.Max(0.001, total.Elapsed.TotalSeconds))
                        End If
                    End While
                    res.AverageMBps = res.BytesRead / 1048576.0 / Math.Max(0.001, total.Elapsed.TotalSeconds)
                    progress?.Invoke(res.BytesRead, length, res.AverageMBps)
                Finally
                    Marshal.FreeHGlobal(raw)
                End Try
            End Using
            Return res
        End Function

        Private Function ReadAt(h As SafeFileHandle, pos As Long, buf As IntPtr, count As Integer) As Boolean
            Dim np As Long
            If Not SetFilePointerEx(h, pos, np, 0) Then Return False
            Dim got As Integer = 0
            Return ReadFile(h, buf, count, got, IntPtr.Zero) AndAlso got = count
        End Function

        Public Function RunAsync(diskNumber As Integer, progress As Action(Of Long, Long, Double), ct As CancellationToken) As Task(Of SurfaceScanResult)
            Return Task.Factory.StartNew(Function() Run(diskNumber, progress, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)
        End Function
    End Module
End Namespace

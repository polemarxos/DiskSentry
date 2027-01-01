Option Strict On

Imports System.Collections.Concurrent
Imports System.Collections.Generic

Namespace DiskSentry

    ''' <summary>
    ''' Most programs write into the Windows file cache and Windows ("System") writes it to disk a few seconds later.
    ''' This remembers which program last wrote each file, so those delayed writes can be credited to it - but only for
    ''' ordinary files, only shortly after the program wrote, and only while the program is still running.
    ''' Windows' own bookkeeping files ($LogFile, $Mft, the page file...) are never credited: every program touches them,
    ''' and crediting them once made a folder scan look like gigabytes of writes.
    ''' </summary>
    Public Class CacheAttribution
        ''' <summary>Windows writes cached data within seconds; anything later isn't that program's write any more.</summary>
        Public Const WindowSeconds As Integer = 90
        Private Const MaxFiles As Integer = 200000

        Private Structure Writer
            Public Pid As Integer
            Public Ticks As Long
        End Structure

        Private ReadOnly _last As New ConcurrentDictionary(Of String, Writer)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _exited As New ConcurrentDictionary(Of Integer, Byte)

        ''' <summary>True for files DiskSentry never credits to a program (file system metadata, page/swap/hibernation files).</summary>
        Public Shared Function IsSystemFile(file As String) As Boolean
            If String.IsNullOrEmpty(file) Then Return True
            ' "C:\$LogFile", "C:\$Mft", "C:\$Extend\$UsnJrnl:$J", "\Device\HarddiskVolume3\$Bitmap" ...
            If file.IndexOf("\$", StringComparison.Ordinal) >= 0 Then Return True
            Dim name As String = file.Substring(file.LastIndexOfAny({"\"c, "/"c}) + 1)
            Select Case name.ToLowerInvariant()
                Case "pagefile.sys", "swapfile.sys", "hiberfil.sys"
                    Return True
            End Select
            If file.IndexOf("\System Volume Information\", StringComparison.OrdinalIgnoreCase) >= 0 Then Return True
            Return False
        End Function

        ''' <summary>A program wrote to a file (through the cache).</summary>
        Public Sub Record(file As String, pid As Integer, ticks As Long)
            If pid <= 4 OrElse IsSystemFile(file) Then Return
            If _last.Count > MaxFiles Then _last.Clear()
            _last(file) = New Writer With {.Pid = pid, .Ticks = ticks}
        End Sub

        Public Sub ProcessExited(pid As Integer)
            _exited(pid) = 0
        End Sub

        Public Sub ProcessStarted(pid As Integer)
            Dim b As Byte
            _exited.TryRemove(pid, b)
        End Sub

        ''' <summary>The program a System write to this file belongs to, or -1 when it stays System's.</summary>
        Public Function Owner(file As String, ticks As Long) As Integer
            If IsSystemFile(file) Then Return -1
            Dim w As Writer
            If Not _last.TryGetValue(file, w) Then Return -1
            If _exited.ContainsKey(w.Pid) Then Return -1
            If ticks - w.Ticks > WindowSeconds * TimeSpan.TicksPerSecond OrElse ticks < w.Ticks - TimeSpan.TicksPerSecond Then Return -1
            Return w.Pid
        End Function
    End Class
End Namespace

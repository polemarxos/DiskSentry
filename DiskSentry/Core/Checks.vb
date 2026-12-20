Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text.RegularExpressions

Namespace DiskSentry

    Public Class CheckResult
        Public Property Level As HealthLevel = HealthLevel.Unknown
        Public Property Summary As String = ""
    End Class

    ''' <summary>Reads the outcome of chkdsk and defrag from their (English) output; other languages fall back to the exit code.</summary>
    Public Module CheckParser

        Public Function Chkdsk(output As String, exitCode As Integer) As CheckResult
            Dim o As String = If(output, "")
            Dim badKb As Long = 0
            Dim m = Regex.Match(o, "([\d.,]+)\s*KB in bad sectors", RegexOptions.IgnoreCase)
            If m.Success Then Long.TryParse(m.Groups(1).Value.Replace(",", "").Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, badKb)

            If Has(o, "cannot run because the volume is in use") OrElse Has(o, "Chkdsk cannot run because") Then
                Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "The drive is in use, so the repair was scheduled for the next restart (if you answered yes). Restart Windows to run it."}
            End If
            If Has(o, "will be checked the next time the system restarts") OrElse Has(o, "scheduled") AndAlso Has(o, "restart") Then
                Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "The repair is scheduled. Restart Windows to run it (it can take a while; don't turn the PC off)."}
            End If
            If badKb > 0 Then
                Return New CheckResult With {.Level = HealthLevel.Bad, .Summary = Fmt.Bytes(badKb * 1024) & " in bad sectors. The disk surface or flash is damaged - back up and check the SMART page."}
            End If
            If Has(o, "found problems") OrElse Has(o, "found errors") OrElse Has(o, "corruption") AndAlso Not Has(o, "no further action") Then
                Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "File system problems were found. Run ""Fix errors"" to repair them."}
            End If
            If Has(o, "found no problems") OrElse Has(o, "No further action is required") OrElse Has(o, "made corrections to the file system") Then
                Dim fixedIt As Boolean = Has(o, "made corrections")
                Return New CheckResult With {.Level = HealthLevel.Good, .Summary = If(fixedIt, "Problems were found and fixed.", "No problems found.")}
            End If
            ' exit codes: 0 no errors, 1 errors fixed, 2 cleanup done, 3 could not check / errors not fixed
            Select Case exitCode
                Case 0 : Return New CheckResult With {.Level = HealthLevel.Good, .Summary = "No problems found."}
                Case 1 : Return New CheckResult With {.Level = HealthLevel.Good, .Summary = "Problems were found and fixed."}
                Case 2 : Return New CheckResult With {.Level = HealthLevel.Good, .Summary = "Cleanup done, no problems left."}
                Case Else : Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "Check disk could not finish or found problems it didn't fix (exit code " & exitCode & "). Read the output, then try ""Fix errors""."}
            End Select
        End Function

        Public Function Optimize(output As String, exitCode As Integer, isSsd As Boolean) As CheckResult
            Dim o As String = If(output, "")
            If exitCode = 0 Then
                Return New CheckResult With {.Level = HealthLevel.Good, .Summary = If(isSsd, "TRIM sent: the SSD knows which blocks are free (keeps it fast and lowers wear).", "Done.")}
            End If
            If Has(o, "not supported") Then Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "This drive doesn't support this operation (common for USB disks and some RAID setups)."}
            Return New CheckResult With {.Level = HealthLevel.Caution, .Summary = "Optimize drives ended with code 0x" & exitCode.ToString("X", CultureInfo.InvariantCulture) & ". See the output."}
        End Function

        Private Function Has(s As String, part As String) As Boolean
            Return s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0
        End Function
    End Module

    ''' <summary>Results of the read-only surface scan.</summary>
    Public Class SurfaceScanResult
        Public Property BytesRead As Long
        Public Property TotalBytes As Long
        Public Property SlowBlocks As Integer
        Public Property VerySlowBlocks As Integer
        Public Property BadBlocks As New List(Of Long)        ' byte offsets that could not be read
        Public Property AverageMBps As Double
        Public Property Cancelled As Boolean

        Public Const SlowMs As Double = 300
        Public Const VerySlowMs As Double = 1500

        Public Sub Count(ms As Double)
            If ms >= VerySlowMs Then
                VerySlowBlocks += 1
            ElseIf ms >= SlowMs Then
                SlowBlocks += 1
            End If
        End Sub

        Public ReadOnly Property Level As HealthLevel
            Get
                If BadBlocks.Count > 0 Then Return HealthLevel.Bad
                If VerySlowBlocks > 5 Then Return HealthLevel.Caution
                Return HealthLevel.Good
            End Get
        End Property

        Public Function Summary() As String
            Dim done As String = If(Cancelled, "Stopped after " & Fmt.Bytes(BytesRead) & " of " & Fmt.Bytes(TotalBytes) & ". ", "Read the whole disk (" & Fmt.Bytes(BytesRead) & "). ")
            done &= "Average " & AverageMBps.ToString("0", CultureInfo.InvariantCulture) & " MB/s. "
            If BadBlocks.Count > 0 Then Return done & BadBlocks.Count & " block(s) could not be read - the disk has bad sectors. Copy your data off it now."
            If VerySlowBlocks > 5 Then Return done & VerySlowBlocks & " very slow block(s) (over " & CInt(VerySlowMs) & " ms): the disk struggled to read them. Often the first sign of weak sectors - back up and watch SMART."
            If SlowBlocks + VerySlowBlocks > 0 Then Return done & "No unreadable blocks; " & (SlowBlocks + VerySlowBlocks) & " slow one(s), which is normal when other programs use the disk at the same time."
            Return done & "No unreadable or slow blocks."
        End Function
    End Class
End Namespace

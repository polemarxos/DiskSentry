Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net
Imports System.Text

Namespace DiskSentry

    ''' <summary>A self-contained HTML report: disks, wear forecast, top writers, suggestions.</summary>
    Public Module HtmlReport

        Private Function H(s As String) As String
            Return WebUtility.HtmlEncode(If(s, ""))
        End Function

        Private Function LevelColor(l As HealthLevel) As String
            Select Case l
                Case HealthLevel.Good : Return "#16a34a"
                Case HealthLevel.Caution : Return "#d97706"
                Case HealthLevel.Bad : Return "#dc2626"
                Case Else : Return "#6b7280"
            End Select
        End Function

        Public Function Build(version As String, pcName As String, disks As List(Of DiskInfo), forecasts As Dictionary(Of String, WearForecast),
                              writers7 As List(Of AppTotal), days7 As Integer, advice As List(Of Advice)) As String
            Dim sb As New StringBuilder()
            sb.Append("<!DOCTYPE html><html lang=""en""><head><meta charset=""utf-8""><title>DiskSentry report</title><style>")
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:32px;color:#111827;background:#f9fafb}h1{margin:0 0 4px}h2{margin-top:32px;border-bottom:2px solid #e5e7eb;padding-bottom:6px}")
            sb.Append(".card{background:#fff;border:1px solid #e5e7eb;border-radius:10px;padding:16px 20px;margin:12px 0}.pill{display:inline-block;color:#fff;border-radius:12px;padding:2px 12px;font-weight:600;font-size:13px}")
            sb.Append("table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:6px 10px;border-bottom:1px solid #f0f0f0;font-size:14px}th{color:#6b7280;font-weight:600}.muted{color:#6b7280}ul{margin:6px 0}")
            sb.Append("</style></head><body>")
            sb.Append("<h1>DiskSentry report</h1><div class=""muted"">").Append(H(pcName)).Append(" &bull; ").Append(H(DateTime.Now.ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture))).Append(" &bull; DiskSentry ").Append(H(version)).Append("</div>")

            sb.Append("<h2>Disks</h2>")
            For Each d In disks
                sb.Append("<div class=""card""><b>").Append(H(d.Title)).Append("</b> <span class=""pill"" style=""background:").Append(LevelColor(d.Level)).Append(""">").Append(Fmt.LevelText(d.Level)).Append("</span>")
                sb.Append("<table><tr><th>Type</th><td>").Append(H(d.KindText)).Append("</td><th>Size</th><td>").Append(H(Fmt.Bytes(d.SizeBytes))).Append("</td></tr>")
                sb.Append("<tr><th>Health left</th><td>").Append(If(d.HealthPercent >= 0, d.HealthPercent & " %", "-")).Append("</td><th>Written (lifetime)</th><td>").Append(H(Fmt.DecimalTb(d.WrittenBytes))).Append("</td></tr>")
                sb.Append("<tr><th>Temperature</th><td>").Append(If(d.TemperatureC > 0, d.TemperatureC & " &deg;C", "-")).Append("</td><th>Powered on</th><td>").Append(H(Fmt.Hours(d.PowerOnHours))).Append("</td></tr>")
                sb.Append("<tr><th>Serial</th><td>").Append(H(d.Serial)).Append("</td><th>Firmware</th><td>").Append(H(d.Firmware)).Append("</td></tr></table>")
                If d.Problems.Count > 0 Then
                    sb.Append("<ul>")
                    For Each p In d.Problems
                        sb.Append("<li>").Append(H(p)).Append("</li>")
                    Next
                    sb.Append("</ul>")
                End If
                Dim f As WearForecast = Nothing
                If forecasts IsNot Nothing AndAlso forecasts.TryGetValue(d.Key, f) AndAlso f.Summary <> "" Then sb.Append("<p>").Append(H(f.Summary)).Append("</p>")
                sb.Append("</div>")
            Next

            sb.Append("<h2>What wrote the most (last ").Append(days7).Append(" day(s) recorded)</h2><div class=""card"">")
            If writers7 Is Nothing OrElse writers7.Count = 0 Then
                sb.Append("<p class=""muted"">Nothing recorded yet. DiskSentry records while it runs.</p>")
            Else
                sb.Append("<table><tr><th>Program</th><th>Written</th><th>Per day</th><th>Read</th><th>What it is</th></tr>")
                For Each w In writers7.Take(25)
                    Dim n = AppKnowledge.Find(w.App)
                    sb.Append("<tr><td>").Append(H(w.App)).Append("</td><td>").Append(H(Fmt.Bytes(w.Written))).Append("</td><td>").Append(H(Fmt.Bytes(CLng(w.Written / Math.Max(1, days7))))).Append("</td><td>").Append(H(Fmt.Bytes(w.Read))).Append("</td><td class=""muted"">").Append(H(If(n Is Nothing, "", n.Friendly))).Append("</td></tr>")
                Next
                sb.Append("</table>")
            End If
            sb.Append("</div>")

            sb.Append("<h2>Suggestions</h2>")
            For Each a In advice.Where(Function(x) Not x.IsApplied)
                sb.Append("<div class=""card""><b>").Append(H(a.Title)).Append("</b> <span class=""muted"">(").Append(a.Impact.ToString().ToLowerInvariant()).Append(" impact)</span><p>").Append(H(a.Detail).Replace(vbCrLf, "<br>")).Append("</p></div>")
            Next
            sb.Append("</body></html>")
            Return sb.ToString()
        End Function
    End Module
End Namespace

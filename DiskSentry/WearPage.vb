Option Strict Off

Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Linq
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>SSD wear over time with a forecast, and how much was written each day.</summary>
    Public Class WearPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _disk As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = Ui.Dpx(480), .Margin = Ui.DpxPad(0, 4, 8, 0)}
        Private ReadOnly _summary As Label
        Private ReadOnly _chart As New WearChart()

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill
            Dim bar = Ui.Toolbar()
            bar.Controls.Add(_disk)
            AddHandler _disk.SelectedIndexChanged, Sub() Draw()

            Dim top As New Panel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(72), .Padding = Ui.DpxPad(18, 10, 18, 6), .Tag = "card"}
            _summary = Ui.Lbl("", Ui.FontBody)
            _summary.AutoSize = False
            _summary.Dock = DockStyle.Fill
            top.Controls.Add(_summary)

            _chart.Dock = DockStyle.Fill
            Controls.Add(_chart)
            Controls.Add(top)
            Controls.Add(bar)
            AddHandler _state.DisksChanged, Sub() FillDisks()
            AddHandler VisibleChanged, Sub()
                                           If Visible Then Draw()
                                       End Sub
        End Sub

        Private Sub FillDisks()
            Dim keep As String = If(TryCast(_disk.SelectedItem, DiskItem)?.Key, "")
            _disk.Items.Clear()
            ' SSDs first: wear is about them
            For Each d In _state.Disks.OrderBy(Function(x) If(x.IsSsd, 0, 1)).ThenBy(Function(x) x.Number)
                _disk.Items.Add(New DiskItem With {.Key = d.Key, .Number = d.Number, .Text = d.Title & "  -  " & d.KindText & If(d.Model <> "" AndAlso d.SizeBytes > 0, ", " & Fmt.Bytes(d.SizeBytes), "")})
            Next
            If _disk.Items.Count > 0 Then _disk.SelectedIndex = 0
            For i As Integer = 0 To _disk.Items.Count - 1
                If DirectCast(_disk.Items(i), DiskItem).Key = keep Then _disk.SelectedIndex = i
            Next
        End Sub

        Private Class DiskItem
            Public Key As String = ""
            Public Number As Integer
            Public Text As String = ""
            Public Overrides Function ToString() As String
                Return Text
            End Function
        End Class

        Private Sub Draw()
            Dim it = TryCast(_disk.SelectedItem, DiskItem)
            Dim d = If(it Is Nothing, Nothing, _state.Disks.FirstOrDefault(Function(x) x.Key = it.Key))
            If d Is Nothing Then
                _summary.Text = If(_state.DisksLoaded, "No disks.", "Reading the disks...")
                _chart.SetData(Nothing, Nothing, Nothing, Nothing)
                Return
            End If
            Dim samples = _state.Wear.ForDisk(d.Key)
            Dim f = _state.Forecast(d)
            Dim days = _state.LastDays(30)
            Dim daily = WriteHistoryStore.DailyWritten(days, d.Number)
            Dim parts As New List(Of String)
            parts.Add(If(d.HealthPercent >= 0, "Health left: " & d.HealthPercent & " %", If(d.IsSsd, "This SSD doesn't report its wear.", "Hard disk (no wear counter).")))
            If d.WrittenBytes >= 0 Then parts.Add("Written over its life: " & Fmt.DecimalTb(d.WrittenBytes))
            If f.WritesPerDay >= 0 Then parts.Add("Recent writes: " & Fmt.Bytes(CLng(f.WritesPerDay)) & " per day (from " & f.WritesBasis & ")")
            _summary.Text = String.Join("     " & ChrW(&H2022) & "     ", parts) & vbCrLf & f.Summary
            _chart.SetData(d, samples, f, daily)
        End Sub

        Public Sub SelectForTest(i As Integer)
            If i < _disk.Items.Count Then _disk.SelectedIndex = i
        End Sub
    End Class

    ''' <summary>Two charts: health % over time (with the forecast line) and bytes written per day.</summary>
    Public Class WearChart
        Inherits Control

        Private _disk As DiskInfo
        Private _samples As List(Of WearSample)
        Private _forecast As WearForecast
        Private _daily As List(Of KeyValuePair(Of String, Long))

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        End Sub

        Public Sub SetData(d As DiskInfo, samples As List(Of WearSample), f As WearForecast, daily As List(Of KeyValuePair(Of String, Long)))
            _disk = d : _samples = samples : _forecast = f : _daily = daily
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.Clear(UiTheme.PageBg)
            g.SmoothingMode = SmoothingMode.AntiAlias
            If _disk Is Nothing Then Return
            Dim pad As Integer = Ui.Dpx(16)
            Dim h As Integer = (Height - pad * 3) \ 2
            If h < Ui.Dpx(80) Then Return
            Dim r1 As New Rectangle(pad, pad, Width - pad * 2, h)
            Dim r2 As New Rectangle(pad, pad * 2 + h, Width - pad * 2, h)
            DrawHealth(g, r1)
            DrawDaily(g, r2)
        End Sub

        Private Sub Card(g As Graphics, r As Rectangle, title As String, ByRef plot As Rectangle)
            Using path = UiTheme.RoundedRect(r, Ui.Dpx(8)), b As New SolidBrush(UiTheme.CardBg), p As New Pen(UiTheme.Border)
                g.FillPath(b, path)
                g.DrawPath(p, path)
            End Using
            TextRenderer.DrawText(g, title, Ui.FontSection, New Point(r.X + Ui.Dpx(14), r.Y + Ui.Dpx(10)), UiTheme.TextPrimary)
            plot = New Rectangle(r.X + Ui.Dpx(64), r.Y + Ui.Dpx(42), r.Width - Ui.Dpx(84), r.Height - Ui.Dpx(72))
        End Sub

        Private Sub AxisLabel(g As Graphics, text As String, x As Integer, y As Integer, Optional right As Boolean = False)
            Dim sz = TextRenderer.MeasureText(text, Ui.FontSmall)
            TextRenderer.DrawText(g, text, Ui.FontSmall, New Point(If(right, x - sz.Width, x - sz.Width \ 2), y), UiTheme.TextMuted)
        End Sub

        Private Sub DrawHealth(g As Graphics, r As Rectangle)
            Dim plot As Rectangle
            Card(g, r, "Health left over time", plot)
            Dim pts = If(_samples, New List(Of WearSample)).Where(Function(s) s.HealthPercent >= 0).ToList()
            If pts.Count = 0 Then
                TextRenderer.DrawText(g, If(_disk.IsSsd, "No wear readings yet. DiskSentry saves one each day it runs.", "Hard disks have no wear percentage."),
                                      Ui.FontBody, plot, UiTheme.TextMuted, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak)
                Return
            End If
            Dim first As DateTime = pts.First().DayDate()
            Dim last As DateTime = DateTime.Today
            Dim fcEnd As DateTime? = Nothing
            If _forecast IsNot Nothing AndAlso _forecast.EndDate.HasValue AndAlso _forecast.DaysLeft < 365 * 15 Then fcEnd = _forecast.EndDate.Value
            Dim xMax As DateTime = If(fcEnd.HasValue, fcEnd.Value, last)
            If (xMax - first).TotalDays < 30 Then xMax = first.AddDays(30)
            Dim span As Double = Math.Max(1, (xMax - first).TotalDays)
            Dim X = Function(d As DateTime) CSng(plot.X + (d - first).TotalDays / span * plot.Width)
            Dim Y = Function(v As Double) CSng(plot.Bottom - v / 100.0 * plot.Height)

            Using grid As New Pen(UiTheme.Border) With {.DashStyle = DashStyle.Dot}
                For Each v In {0, 25, 50, 75, 100}
                    g.DrawLine(grid, plot.X, Y(v), plot.Right, Y(v))
                    AxisLabel(g, v & " %", plot.X - Ui.Dpx(6), CInt(Y(v)) - Ui.Dpx(8), True)
                Next
            End Using
            AxisLabel(g, first.ToString("d MMM yyyy", CultureInfo.CurrentCulture), plot.X + Ui.Dpx(30), plot.Bottom + Ui.Dpx(6))
            AxisLabel(g, xMax.ToString("MMM yyyy", CultureInfo.CurrentCulture), plot.Right - Ui.Dpx(30), plot.Bottom + Ui.Dpx(6))

            Dim line = pts.Select(Function(s) New PointF(X(s.DayDate()), Y(s.HealthPercent))).ToList()
            If line.Count = 1 Then line.Add(New PointF(X(last), line(0).Y))
            Using pen As New Pen(UiTheme.Accent, Ui.Dpx(3))
                g.DrawLines(pen, line.ToArray())
            End Using
            For Each p In line
                Using b As New SolidBrush(UiTheme.Accent)
                    g.FillEllipse(b, p.X - Ui.Dpx(3), p.Y - Ui.Dpx(3), Ui.Dpx(6), Ui.Dpx(6))
                End Using
            Next
            If fcEnd.HasValue Then
                Using pen As New Pen(UiTheme.Warn, Ui.Dpx(2)) With {.DashStyle = DashStyle.Dash}
                    g.DrawLine(pen, line.Last(), New PointF(X(fcEnd.Value), Y(0)))
                End Using
                AxisLabel(g, "forecast", CInt(X(fcEnd.Value)) - Ui.Dpx(30), CInt(Y(0)) - Ui.Dpx(22))
            End If
        End Sub

        Private Sub DrawDaily(g As Graphics, r As Rectangle)
            Dim plot As Rectangle
            Card(g, r, "Written per day to this disk (last 30 days, recorded by DiskSentry)", plot)
            If _daily Is Nothing OrElse _daily.All(Function(kv) kv.Value = 0) Then
                TextRenderer.DrawText(g, "Nothing recorded yet. DiskSentry records while it runs.", Ui.FontBody, plot, UiTheme.TextMuted,
                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
                Return
            End If
            Dim max As Long = Math.Max(1, _daily.Max(Function(kv) kv.Value))
            Dim n As Integer = _daily.Count
            Dim bw As Single = plot.Width / CSng(n)
            Using grid As New Pen(UiTheme.Border) With {.DashStyle = DashStyle.Dot}
                For Each fr In {0.0, 0.5, 1.0}
                    Dim y As Single = CSng(plot.Bottom - fr * plot.Height)
                    g.DrawLine(grid, plot.X, y, plot.Right, y)
                    AxisLabel(g, Fmt.Bytes(CLng(max * fr)), plot.X - Ui.Dpx(6), CInt(y) - Ui.Dpx(8), True)
                Next
            End Using
            For i As Integer = 0 To n - 1
                Dim v = _daily(i).Value
                Dim bh As Single = CSng(v / CDbl(max) * plot.Height)
                Using b As New SolidBrush(If(i = n - 1, UiTheme.Warn, UiTheme.Accent))
                    g.FillRectangle(b, plot.X + i * bw + bw * 0.15F, plot.Bottom - bh, bw * 0.7F, bh)
                End Using
                If i = 0 OrElse i = n - 1 OrElse i = n \ 2 Then
                    Dim dd As DateTime
                    If DateTime.TryParseExact(_daily(i).Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, dd) Then
                        AxisLabel(g, dd.ToString("d MMM", CultureInfo.CurrentCulture), CInt(plot.X + i * bw + bw / 2), plot.Bottom + Ui.Dpx(6))
                    End If
                End If
            Next
        End Sub
    End Class
End Namespace

Option Strict Off

Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>Which programs write (and read) how much, live or over days and months.</summary>
    Public Class WritersPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _range As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = Ui.Dpx(150), .Margin = Ui.DpxPad(0, 4, 8, 0)}
        Private ReadOnly _disk As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = Ui.Dpx(170), .Margin = Ui.DpxPad(0, 4, 8, 0)}
        Private ReadOnly _filter As New TextBox With {.Width = Ui.Dpx(160), .Margin = Ui.DpxPad(0, 5, 8, 0), .PlaceholderText = "Filter programs"}
        Private ReadOnly _files As New CheckBox With {.Text = "Show files", .AutoSize = True, .Margin = Ui.DpxPad(0, 8, 12, 0)}
        Private ReadOnly _hideSys As New CheckBox With {.Text = "Hide System", .AutoSize = True, .Margin = Ui.DpxPad(0, 8, 12, 0)}
        Private ReadOnly _info As Label
        Private ReadOnly _list As BufferedListView
        Private ReadOnly _detail As FlowLayoutPanel
        Private ReadOnly _timer As New Timer With {.Interval = 2000}
        Private _sortCol As Integer = 1
        Private _sortAsc As Boolean = False
        Private _rows As New List(Of Row)
        Private _lastHistoryLoad As DateTime = DateTime.MinValue
        Private _splitSet As Boolean

        Private Class Row
            Public App As String = ""
            Public Path As String = ""
            Public Cells As String()
            Public Keys As Object()
            Public PerDisk As Dictionary(Of Integer, Long)
            Public Written As Long
        End Class

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill
            _range.Items.AddRange({"Live (right now)", "Today", "Last 7 days", "Last 30 days", "Last 12 months"})
            _range.SelectedIndex = _state.Settings.WritersRange

            Dim bar = Ui.Toolbar()
            Dim bCsv = Ui.Btn("Export CSV...", ButtonKind.Neutral)
            Dim fl = Ui.Lbl("Filter", Ui.FontBody)
            fl.Margin = Ui.DpxPad(4, 8, 6, 0)
            bar.Controls.AddRange({_range, _disk, fl, _filter, _hideSys, _files, bCsv})
            AddHandler _range.SelectedIndexChanged, Sub()
                                                        _state.Settings.WritersRange = _range.SelectedIndex
                                                        _state.Settings.Save()
                                                        _sortCol = 1 : _sortAsc = False
                                                        _lastHistoryLoad = DateTime.MinValue
                                                        Reload()
                                                    End Sub
            AddHandler _disk.SelectedIndexChanged, Sub()
                                                       _lastHistoryLoad = DateTime.MinValue
                                                       Reload()
                                                   End Sub
            AddHandler _filter.TextChanged, Sub() Reload()
            AddHandler _files.CheckedChanged, Sub() Reload()
            _hideSys.Checked = _state.Settings.HideSystem
            AddHandler _hideSys.CheckedChanged, Sub()
                                                    _state.Settings.HideSystem = _hideSys.Checked
                                                    _state.Settings.Save()
                                                    Reload()
                                                End Sub
            AddHandler bCsv.Click, Sub() ExportCsv()

            Dim infoBar As New Panel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(28), .Padding = Ui.DpxPad(16, 4, 16, 0), .Tag = "card"}
            _info = Ui.Lbl("", Ui.FontSmall, "muted")
            _info.Dock = DockStyle.Fill
            _info.AutoSize = False
            infoBar.Controls.Add(_info)

            _list = Ui.List("Program|230", "Written|110", "c2|110", "c3|110", "c4|90", "c5|360")
            AddHandler _list.ColumnClick, Sub(s, e)
                                              If e.Column = _sortCol Then _sortAsc = Not _sortAsc Else _sortCol = e.Column : _sortAsc = (e.Column = 0)
                                              _list.SortColumn = _sortCol
                                              _list.SortAscending = _sortAsc
                                              Render()
                                          End Sub
            AddHandler _list.SelectedIndexChanged, Sub() ShowDetail()
            Dim menu As New ContextMenuStrip()
            Dim miIgnore = menu.Items.Add("Don't alert me about this program")
            AddHandler menu.Opening, Sub(s, e)
                                         Dim r = If(_list.SelectedItems.Count > 0, TryCast(_list.SelectedItems(0).Tag, Row), Nothing)
                                         If r Is Nothing OrElse AlertFilter.IsSystem(r.App) Then
                                             e.Cancel = True
                                             Return
                                         End If
                                         Dim ignored = _state.Settings.AlertIgnoreApps.Contains(r.App, StringComparer.OrdinalIgnoreCase)
                                         miIgnore.Text = If(ignored, "Alert me about " & r.App & " again", "Don't alert me about " & r.App)
                                     End Sub
            AddHandler miIgnore.Click, Sub()
                                           Dim r = If(_list.SelectedItems.Count > 0, TryCast(_list.SelectedItems(0).Tag, Row), Nothing)
                                           If r Is Nothing Then Return
                                           Dim l = _state.Settings.AlertIgnoreApps
                                           If l.Contains(r.App, StringComparer.OrdinalIgnoreCase) Then
                                               l.RemoveAll(Function(a) String.Equals(a, r.App, StringComparison.OrdinalIgnoreCase))
                                               Ui.Status(Me, r.App & " can alert again")
                                           Else
                                               l.Add(r.App)
                                               Ui.Status(Me, "No more alerts about " & r.App)
                                           End If
                                           _state.Settings.Save()
                                       End Sub
            UiTheme.ApplyMenu(menu)
            _list.ContextMenuStrip = menu
            _detail = Ui.Stack()
            AddHandler _detail.Resize, Sub() Ui.FitStack(_detail)

            Dim split = Ui.Split()
            split.Orientation = Orientation.Horizontal
            split.Panel1.Controls.Add(_list)
            split.Panel2.Controls.Add(_detail)
            split.FixedPanel = FixedPanel.Panel2
            AddHandler split.SizeChanged, Sub()
                                              If _splitSet OrElse split.Height < Ui.Dpx(400) Then Return
                                              _splitSet = True
                                              Try
                                                  split.SplitterDistance = split.Height - Ui.Dpx(170)
                                              Catch
                                              End Try
                                          End Sub
            Controls.Add(split)
            Controls.Add(infoBar)
            Controls.Add(bar)

            AddHandler _state.DisksChanged, Sub() FillDisks()
            AddHandler _timer.Tick, Sub()
                                        If Not Visible OrElse FindForm() Is Nothing OrElse Not FindForm().Visible Then Return
                                        If _range.SelectedIndex = 0 Then
                                            Reload()
                                        ElseIf (DateTime.Now - _lastHistoryLoad).TotalSeconds >= 60 Then
                                            Reload()
                                        End If
                                    End Sub
            AddHandler VisibleChanged, Sub()
                                           If Visible Then Reload()
                                       End Sub
            _timer.Start()
            FillDisks()
        End Sub

        Private Sub FillDisks()
            Dim keep As Integer = If(_disk.SelectedIndex > 0, CInt(TryCast(_disk.SelectedItem, DiskItem)?.Number), -1)
            _disk.Items.Clear()
            _disk.Items.Add(New DiskItem With {.Number = -1, .Text = "All disks"})
            For Each d In _state.Disks
                _disk.Items.Add(New DiskItem With {.Number = d.Number, .Text = _state.DiskName(d.Number)})
            Next
            _disk.SelectedIndex = 0
            For i As Integer = 0 To _disk.Items.Count - 1
                If DirectCast(_disk.Items(i), DiskItem).Number = keep Then _disk.SelectedIndex = i
            Next
        End Sub

        Private Class DiskItem
            Public Number As Integer
            Public Text As String
            Public Overrides Function ToString() As String
                Return Text
            End Function
        End Class

        Private ReadOnly Property DiskFilter As Integer
            Get
                Dim it = TryCast(_disk.SelectedItem, DiskItem)
                Return If(it Is Nothing, -1, it.Number)
            End Get
        End Property

        ' Windows' own writes (file system, page file, cache flushes DiskSentry couldn't credit to a program)
        Private Function IsHidden(app As String) As Boolean
            Return _hideSys.Checked AndAlso (app = "System" OrElse app = "System Idle")
        End Function

        Private Sub SetColumns(names As String())
            For i As Integer = 0 To Math.Min(names.Length, _list.Columns.Count) - 1
                If _list.Columns(i).Text <> names(i) Then _list.Columns(i).Text = names(i)
            Next
            _list.SortColumn = _sortCol
            _list.SortAscending = _sortAsc
        End Sub

        Public Sub Reload()
            _files.Visible = (_range.SelectedIndex = 0)
            Dim f As String = _filter.Text.Trim()
            Dim rows As New List(Of Row)
            If _range.SelectedIndex = 0 Then
                ' live: the last few seconds from the kernel trace (this table ignores the disk filter for files without a disk)
                SetColumns(If(_files.Checked, {"Program", "Write rate", "Read rate", "Written", "Read", "File"},
                                              {"Program", "Write rate", "Read rate", "Written", "Read", "Files"}))
                Dim snap = _state.Live.Snapshot(DateTime.UtcNow.Ticks, Not _files.Checked, f)
                For Each r In snap
                    If IsHidden(r.Process) Then Continue For
                    rows.Add(New Row With {.App = r.Process, .Path = _state.Monitor.Programs.PathOf(r.Pid), .Written = r.TotalWrite,
                        .Cells = {r.Process, Fmt.Rate(r.WritePerSec), Fmt.Rate(r.ReadPerSec), Fmt.Bytes(r.TotalWrite), Fmt.Bytes(r.TotalRead), If(_files.Checked, r.File, r.FileCount.ToString(CultureInfo.InvariantCulture))},
                        .Keys = {r.Process, r.WritePerSec, r.ReadPerSec, r.TotalWrite, r.TotalRead, If(_files.Checked, CObj(r.File), CObj(r.FileCount))}})
                Next
                If _state.Monitor.IsRunning Then
                    Dim credited = _state.Monitor.CacheCreditedBytes
                    _info.Text = "Live since " & _state.MonitorSince.Value.ToString("HH:mm", CultureInfo.CurrentCulture) & ". Rates are the average of the last " & IoAggregator.WindowSeconds &
                                 " seconds." & If(credited > 0, " " & Fmt.Bytes(credited) & " of Windows' delayed cache writes were credited to the programs that made them.", "")
                Else
                    _info.Text = If(_state.Settings.MonitorWrites, "Write monitoring could not start: " & _state.Monitor.LastError, "Write monitoring is off (Settings).")
                End If
            Else
                SetColumns({"Program", "Written", "Per day", "Read", "Days", "What it is"})
                Dim n As Integer = {1, 1, 7, 30, 365}(_range.SelectedIndex)
                Dim days = _state.LastDays(n)
                _lastHistoryLoad = DateTime.Now
                Dim withData = AppState.DaysWithData(days)
                Dim totals = WriteHistoryStore.Totals(days, DiskFilter).Where(Function(t) Not IsHidden(t.App)).ToList()
                Dim sum As Long = totals.Sum(Function(t) t.Written)
                For Each t In totals
                    If f <> "" AndAlso t.App.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
                    Dim note = AppKnowledge.Find(t.App)
                    Dim perDay As Long = CLng(t.Written / Math.Max(1, withData))
                    Dim share As String = If(sum > 0, (t.Written * 100.0 / sum).ToString("0", CultureInfo.InvariantCulture) & " %  ", "")
                    rows.Add(New Row With {.App = t.App, .Path = t.Path, .PerDisk = t.WrittenPerDisk, .Written = t.Written,
                        .Cells = {t.App, Fmt.Bytes(t.Written), Fmt.Bytes(perDay), Fmt.Bytes(t.Read), t.Days.ToString(CultureInfo.InvariantCulture), share & If(note Is Nothing, "", note.Friendly)},
                        .Keys = {t.App, t.Written, perDay, t.Read, t.Days, t.Written}})
                Next
                _info.Text = If(withData = 0, "Nothing recorded in this period yet. DiskSentry records while it runs - keep it in the tray (Settings) to build up the history.",
                                Fmt.Bytes(sum) & " written in total on " & withData & " recorded day(s)" & If(DiskFilter >= 0, " to " & _state.DiskName(DiskFilter), "") & ". " &
                                If(_state.Monitor.IsRunning, "Recording now.", "Not recording right now.") & If(_hideSys.Checked, " System (Windows' own writes) is hidden.", ""))
            End If
            _rows = rows
            Render()
        End Sub

        Private Sub Render()
            Dim keep As String = If(_list.SelectedItems.Count > 0, _list.SelectedItems(0).Text & "|" & _list.SelectedItems(0).SubItems(5).Text, "")
            Dim sorted As IEnumerable(Of Row)
            Dim key As Func(Of Row, Object) = Function(r) r.Keys(_sortCol)
            sorted = If(_sortAsc, _rows.OrderBy(key), _rows.OrderByDescending(key))
            Dim topWritten As Long = If(_rows.Count > 0, _rows.Max(Function(r) r.Written), 0)
            _list.BeginUpdate()
            _list.Items.Clear()
            For Each r In sorted.Take(500)
                Dim it As New ListViewItem(r.Cells) With {.Tag = r}
                If topWritten > 0 AndAlso r.Written >= topWritten \ 2 AndAlso r.Written > 1024L * 1024 * 100 Then it.ForeColor = UiTheme.Warn
                _list.Items.Add(it)
                If it.Text & "|" & it.SubItems(5).Text = keep Then it.Selected = True
            Next
            _list.EndUpdate()
            If _list.SelectedItems.Count = 0 AndAlso _detail.Controls.Count = 0 Then ShowDetail()
        End Sub

        Private Sub ShowDetail()
            _detail.SuspendLayout()
            Ui.ClearPanel(_detail)
            Dim r = If(_list.SelectedItems.Count > 0, TryCast(_list.SelectedItems(0).Tag, Row), Nothing)
            Dim w As Integer = Math.Max(300, _detail.ClientSize.Width - Ui.Dpx(60))
            If r Is Nothing Then
                _detail.Controls.Add(Ui.Para("Select a program to see what it writes and what you can do about it. Click a column to sort.", w, Ui.FontBody, "muted"))
            Else
                Dim note = AppKnowledge.Find(r.App)
                _detail.Controls.Add(Ui.Lbl(r.App & If(note IsNot Nothing, "  -  " & note.Friendly, ""), Ui.FontSection))
                If r.Path <> "" Then _detail.Controls.Add(Ui.Para(r.Path, w, Ui.FontSmall, "muted"))
                If note IsNot Nothing Then
                    _detail.Controls.Add(Ui.Para("What it writes: " & note.Why, w))
                    _detail.Controls.Add(Ui.Para("What you can do: " & note.Tip, w))
                Else
                    _detail.Controls.Add(Ui.Para("No notes for this program. Look in its settings for a cache, log or download folder: a smaller cache, less logging, or a folder on another disk lowers its writes.", w))
                End If
                If r.PerDisk IsNot Nothing AndAlso r.PerDisk.Count > 0 Then
                    _detail.Controls.Add(Ui.Para("By disk: " & String.Join(",  ", r.PerDisk.OrderByDescending(Function(kv) kv.Value).Select(Function(kv) _state.DiskName(kv.Key) & " " & Fmt.Bytes(kv.Value))), w, Ui.FontBody))
                End If
                If r.Path <> "" AndAlso File.Exists(r.Path) Then
                    Dim b = Ui.Btn("Show program file", ButtonKind.Neutral)
                    Dim p As String = r.Path
                    AddHandler b.Click, Sub() FixRunner.ShowInExplorer(p)
                    _detail.Controls.Add(b)
                End If
            End If
            UiTheme.Apply(_detail)
            _detail.ResumeLayout()
        End Sub

        Private Sub ExportCsv()
            Using sfd As New SaveFileDialog With {.Filter = "CSV (*.csv)|*.csv", .FileName = "DiskSentry writes " & DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) & ".csv",
                                                   .InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)}
                If sfd.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    Dim lines As New List(Of String) From {String.Join(",", _list.Columns.Cast(Of ColumnHeader)().Select(Function(c) IoAggregator.Csv(c.Text)))}
                    For Each it As ListViewItem In _list.Items
                        lines.Add(String.Join(",", it.SubItems.Cast(Of ListViewItem.ListViewSubItem)().Select(Function(s) IoAggregator.Csv(s.Text))))
                    Next
                    File.WriteAllLines(sfd.FileName, lines, New System.Text.UTF8Encoding(True))
                    Ui.Status(Me, "Saved " & sfd.FileName)
                Catch ex As Exception
                    MessageBox.Show(Me, "Could not save: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End Using
        End Sub

        Public Sub SetRangeForTest(i As Integer)
            _range.SelectedIndex = i
        End Sub

        Public Function TestSummary() As String
            Return _list.Items.Count & " row(s); " & _info.Text & " | top: " & String.Join(" | ", _list.Items.Cast(Of ListViewItem)().Take(5).Select(Function(i) i.Text & " " & i.SubItems(1).Text))
        End Function
    End Class
End Namespace

Option Strict On

Imports System.Collections.Generic

Namespace DiskSentry

    Public Class AppNote
        Public Property Friendly As String = ""
        Public Property Why As String = ""
        Public Property Tip As String = ""
    End Class

    ''' <summary>What well-known programs write to disk, and what can be done about it.</summary>
    Public Module AppKnowledge

        Private ReadOnly _notes As New Dictionary(Of String, AppNote)(StringComparer.OrdinalIgnoreCase)

        Private Sub Add_(names As String, friendly As String, why As String, tip As String)
            For Each n In names.Split(","c)
                _notes(n.Trim()) = New AppNote With {.Friendly = friendly, .Why = why, .Tip = tip}
            Next
        End Sub

        Sub New()
            Add_("System", "Windows (system)", "Windows itself: file system metadata, the page file, and data other programs wrote to the cache that Windows saves later. DiskSentry credits cache writes to the program that made them when it can tell.", "If this is high, check the page file and hibernation suggestions on the ""Reduce writes"" page.")
            Add_("MemCompression,Registry", "Windows memory manager", "Memory compression and the registry hive saves.", "Normal. Constant high values mean the PC is short of RAM.")
            Add_("chrome.exe,msedge.exe,brave.exe,opera.exe,vivaldi.exe", "Web browser (Chromium)", "Page cache, saving open tabs for session restore every few seconds, history and cookie databases, and downloads.", "Close tabs you don't need, clear the cache now and then, and turn off ""Continue running background apps when closed"" in the browser settings.")
            Add_("firefox.exe", "Firefox", "Cache, session restore (saved every 15 seconds by default), history databases.", "In about:config raise browser.sessionstore.interval (e.g. 60000 = once a minute) - it cuts Firefox's writes a lot.")
            Add_("MsMpEng.exe,MpDefenderCoreService.exe,NisSrv.exe", "Microsoft Defender", "Virus definition updates, scan caches and its own logs.", "Normal and important. Don't turn it off; big spikes during scans are expected.")
            Add_("SearchIndexer.exe,SearchProtocolHost.exe,SearchFilterHost.exe", "Windows Search indexer", "Builds the search index of your files, rewritten as files change.", "Exclude big folders that change often (downloads, game folders, VMs, code build folders) in Indexing Options.")
            Add_("TiWorker.exe,TrustedInstaller.exe,MoUsoCoreWorker.exe,wuauclt.exe,UsoClient.exe,setuphost.exe", "Windows Update", "Downloading and installing updates (several GB for feature updates).", "Normal. Big but occasional.")
            Add_("svchost.exe", "Windows service host", "Many Windows services share this name: Windows Update and Delivery Optimization downloads, event logs, SysMain, telemetry.", "If it writes a lot for hours, check Delivery Optimization (it can upload updates to other PCs) on the ""Reduce writes"" page.")
            Add_("CompatTelRunner.exe,DiagTrack", "Windows telemetry", "Compatibility and diagnostic data collection.", "Lower it in Settings > Privacy > Diagnostics & feedback (send only required data).")
            Add_("OneDrive.exe,Dropbox.exe,GoogleDriveFS.exe,MEGAsync.exe,pCloud.exe", "Cloud sync", "Downloads and keeps local copies of your cloud files.", "Use ""Files On-Demand"" (online-only) for folders you rarely open, so they aren't stored locally.")
            Add_("steam.exe,steamwebhelper.exe,steamservice.exe,EpicGamesLauncher.exe,EpicWebHelper.exe,Battle.net.exe,GalaxyClient.exe,EADesktop.exe,upc.exe", "Game launcher", "Game downloads and updates, shader caches, and pre-allocating space for downloads.", "Turn off automatic updates for games you don't play, and put rarely played games on a hard disk.")
            Add_("qbittorrent.exe,utorrent.exe,BitTorrent.exe,transmission-qt.exe,deluge.exe,tixati.exe,Provoli.exe", "Torrent client", "Downloads in many small pieces, and some clients pre-allocate whole files (writing them twice).", "Download to a hard disk if you have one, turn off ""pre-allocate disk space"", and raise the client's disk cache.")
            Add_("vmmem,vmmemWSL,vmwp.exe,VirtualBoxVM.exe,VBoxHeadless.exe,vmware-vmx.exe,qemu-system-x86_64.exe", "Virtual machine", "The VM's own disk writes (its Windows/Linux, updates, swap) land on your disk.", "Keep VM disks on a hard disk if possible, and give the VM enough RAM so it doesn't swap.")
            Add_("ollama.exe,ollama app.exe,LocalMind.exe,lmstudio.exe,LM Studio.exe", "Local AI", "Downloading AI models (often several GB each).", "Big but one-off. Store models on a big secondary disk if your system SSD is small.")
            Add_("obs64.exe,obs32.exe", "OBS Studio", "Recordings and replay buffer.", "Normal while recording. Record to a secondary disk if you record a lot.")
            Add_("Spotify.exe", "Spotify", "Music cache (can grow to 10 GB).", "Settings > Storage: limit the cache size or move it to another disk.")
            Add_("Discord.exe,ms-teams.exe,Teams.exe,Slack.exe,WhatsApp.exe,Telegram.exe", "Chat app", "Media cache and logs.", "Clear the cache in the app's settings now and then.")
            Add_("explorer.exe", "File Explorer", "Copying and moving files, thumbnail cache.", "Normal - it is you copying files.")
            Add_("ffmpeg.exe,HandBrake.exe,HandBrakeCLI.exe,Fotogramma.exe,Subtitle_Machine.exe,SubtitleMachine.exe", "Video tool", "Writing converted video and temporary files.", "Normal while converting. Point the output and temp folder to a secondary disk if you convert a lot.")
            Add_("yt-dlp.exe,MusicDownloader.exe,Music Downloader.exe", "Downloader", "Saving downloads.", "Normal.")
            Add_("Photoshop.exe,AfterFX.exe,Adobe Premiere Pro.exe,Resolve.exe", "Creative app", "Scratch disk and media cache.", "Set the scratch disk / media cache to a secondary disk in the app's preferences.")
            Add_("sqlservr.exe,mysqld.exe,postgres.exe,mongod.exe", "Database server", "Database files and transaction logs.", "Normal for a database. Stop the service when you don't use it.")
            Add_("Code.exe,devenv.exe,MSBuild.exe,dotnet.exe,node.exe,java.exe,gradle.exe,rider64.exe,idea64.exe,studio64.exe", "Development tools", "Build outputs, package caches (NuGet, npm, Gradle) and IDE indexes.", "Normal while building. Clean old build folders and package caches now and then.")
            Add_("DiskSentry.exe", "DiskSentry", "Its own small history files (a few KB a minute).", "Nothing to do.")
        End Sub

        Public Function Find(app As String) As AppNote
            If String.IsNullOrEmpty(app) Then Return Nothing
            Dim n As AppNote = Nothing
            If _notes.TryGetValue(app, n) Then Return n
            If _notes.TryGetValue(IO.Path.GetFileNameWithoutExtension(app), n) Then Return n
            Return Nothing
        End Function
    End Module
End Namespace

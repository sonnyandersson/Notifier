using WindowsSoundNotifier.Core;
var passed=0;
void Check(bool condition,string name){if(!condition)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);passed++;}
var time=DateTimeOffset.UtcNow;
var old=new Notice("slack.id","Slack",1,time);
var fresh=new Notice("slack.id","Slack",2,time.AddSeconds(1));
var tracker=new NoticeTracker();
Check(tracker.Observe([old]).Count==0,"Old notices establish baseline");
Check(tracker.Observe([old,fresh]).SequenceEqual([fresh]),"New notice delivered once");
Check(tracker.Observe([fresh,old]).Count==0,"Reordered synchronization does not replay");
tracker.Observe([]);
Check(tracker.Observe([fresh]).Count==0,"Removal/reappearance does not replay");
Check(tracker.Observe([fresh with {Created=time.AddMinutes(1)}]).Count==1,"Reused ID with new creation time is distinct");
tracker.Reset();Check(tracker.Observe([fresh]).Count==0,"Reauthorization establishes new silent baseline");
var settings=new Settings();
Check(!settings.Discover(old).Enabled,"Unknown apps disabled by default");
settings.Rules[0].Enabled=true;
Check(settings.Discover(old with{Name="Renamed Slack"}).Enabled && settings.Rules.Count==1,"Stable ID preserves rule across rename");
settings.UnknownEnabled=true;
Check(settings.Discover(new("teams.id","Teams",3,time)).Enabled,"Unknown default applied to new sources");
var directory=Path.Combine(Path.GetTempPath(),"WindowsSoundNotifier.Tests-"+Guid.NewGuid());Directory.CreateDirectory(directory);
var reminders=new Settings();
Check(Reminders.Add(reminders,old,time) && Reminders.Add(reminders,fresh,time.AddMinutes(1)),"Multiple acknowledgements tracked independently");
Check(!Reminders.Add(reminders,old,time),"Duplicate notice does not add acknowledgement card");
Check(Reminders.TakeDue(reminders,time.AddMinutes(3).AddTicks(-1)).Count==0,"No reminder before three minutes");
Check(Reminders.TakeDue(reminders,time.AddMinutes(3)).Select(p=>p.Key).SequenceEqual([old.Key]),"First notice reminds at three minutes");
Check(Reminders.TakeDue(reminders,time.AddMinutes(3)).Count==0,"Reminder interval cannot replay");
Check(Reminders.TakeDue(reminders,time.AddMinutes(4)).Single().Key==fresh.Key,"Each notification has independent reminder timing");
Check(Reminders.TakeDue(reminders,time.AddMinutes(27)).Count==2,"Missed intervals coalesce without sound storm");
Check(Reminders.TakeDue(reminders,time.AddMinutes(30)).Count==1 && reminders.Pending.Count==2,"Thirty-minute cutoff per notice preserves cards");
Check(Reminders.TakeDue(reminders,time.AddMinutes(31)).Count==0,"No reminders at or after thirty minutes");
Check(Reminders.Acknowledge(reminders,old.Key) && reminders.Pending.Single().Key==fresh.Key,"Acknowledgement removes only the selected notice");
Check(!Reminders.Acknowledge(reminders,old.Key),"Acknowledgement is idempotent");
var texted=new Settings();var msg=new Notice("teams.id","Teams",9,time,"Anna Svensson","Kan du ringa mig?");
Check(Reminders.Add(texted,msg,time) && texted.Pending[0].Title=="Anna Svensson" && texted.Pending[0].Body=="Kan du ringa mig?","Notification text kept on acknowledgement card");
Check(msg.Key==(msg with{Title="",Body=""}).Key,"Notification text does not affect identity");
var dup=new DuplicateFilter(TimeSpan.FromSeconds(10));
var tabA=new Notice("Chrome","Google Chrome",17388,time,"BiblTasks","10:00 – 10:30");
Check(!dup.IsDuplicate(tabA) && dup.IsDuplicate(tabA with{Id=17391,Created=time.AddMilliseconds(300)}),"Identical text from same app within window is a duplicate");
Check(!dup.IsDuplicate(tabA with{Id=17392,Created=time.AddSeconds(1),Body="11:00 – 11:30"}),"Different text is not a duplicate");
Check(!dup.IsDuplicate(tabA with{AppId="Edge",Id=17393,Created=time.AddSeconds(1)}),"Same text from another app is not a duplicate");
Check(!dup.IsDuplicate(tabA with{Id=17394,Created=time.AddSeconds(11)}),"Same text after the window is a new notice");
Check(!dup.IsDuplicate(new("x","X",1,time)) && !dup.IsDuplicate(new("x","X",2,time)),"Notices without text are never duplicates");
dup.Reset();Check(!dup.IsDuplicate(tabA),"Reset forgets earlier notices");
var card=texted.Pending[0];
Check(card.NextReminder(time)==time.AddMinutes(3) && card.NextReminder(time.AddMinutes(4))==time.AddMinutes(6),"Next reminder time shown before it plays");
Reminders.TakeDue(texted,time.AddMinutes(6));Check(card.NextReminder(time.AddMinutes(6))==time.AddMinutes(9),"Next reminder advances after a reminder");
Check(card.NextReminder(time.AddMinutes(27))==null && card.NextReminder(time.AddMinutes(40))==null,"No next reminder once reminders end");
const string chromeToast="""
<toast launch="0|0|Profile 5|Chrome|0|https://lovable.dev/|p#https://lovable.dev/#1tool-approval-main:agent#00000000000899#tcb:6RL7CUKB" displayTimestamp="2026-11-20T07:01:42Z">
 <visual><binding template="ToastGeneric">
  <text>Waiting for your input</text>
  <text>Review the pending action to continue.</text>
  <text placement="attribution">lovable.dev</text>
  <image placement="appLogoOverride" src="C:\Users\u\AppData\Local\Google\Chrome\User Data\Notification Resources\d81f.tmp" hint-crop="none"/>
 </binding></visual>
</toast>
""";
var chrome=ToastDetails.Parse(chromeToast);
Check(chrome.Attribution=="lovable.dev" && chrome.Texts.SequenceEqual(["Waiting for your input","Review the pending action to continue."]),"Chrome attribution read separately from message text");
Check(chrome.Image.EndsWith(@"Notification Resources\d81f.tmp") && chrome.Site=="https://lovable.dev/" && chrome.Profile=="Profile 5","Chrome icon file, site and profile read from toast XML");
var slack=ToastDetails.Parse("""<toast><visual><binding template="ToastGeneric"><text>Peter</text><text>Tjo</text><image placement="appLogoOverride" hint-crop="circle" src="https://ca.slack-edge.com/x-192"/></binding></visual></toast>""");
Check(slack.Image=="" && slack.Attribution=="" && slack.Site=="","Web images are not used (no network requests)");
Check(ToastDetails.LocalPath("file:///C%3A%5CUsers%5Cu%5CPictures%5Cbild%20%C3%A4.png")==@"C:\Users\u\Pictures\bild ä.png" && ToastDetails.LocalPath(@"\\server\share\x.png")=="" && ToastDetails.LocalPath("ms-appx:///Assets/x.png")=="","Only local file paths accepted as images");
Check(ToastDetails.Parse("not xml")==ToastDetails.Empty && ToastDetails.Parse(null)==ToastDetails.Empty && ToastDetails.Parse("<toast launch=\"0|0|..\\..|Chrome|0|https://a.example/|x\"><visual><binding template=\"ToastGeneric\"/></visual></toast>").Profile=="","Broken XML and unsafe profile names ignored");
var arrival=new DateTimeOffset(2026,11,20,7,1,42,TimeSpan.Zero);
var otherToast=chromeToast.Replace("Waiting for your input","Something else");
Check(ToastDetails.Pick([new(17470,"Chrome",arrival,otherToast),new(17471,"Chrome",arrival,chromeToast)],"Chrome",17471,arrival,"Waiting for your input")?.Attribution=="lovable.dev","Stored toast found by Windows ID");
Check(ToastDetails.Pick([new(17471,"Chrome",arrival,otherToast)],"Chrome",17471,arrival,"Waiting for your input")==null,"Same ID with other headline is not used");
Check(ToastDetails.Pick([new(1,"Chrome",arrival.AddSeconds(40),chromeToast),new(2,"Chrome",arrival.AddSeconds(2),chromeToast),new(3,"Edge",arrival,chromeToast)],"Chrome",99,arrival,"Waiting for your input")!=null
   && ToastDetails.Pick([new(3,"Edge",arrival,chromeToast),new(4,"Chrome",arrival.AddMinutes(2),chromeToast)],"Chrome",99,arrival,"Waiting for your input")==null,"Fallback match requires same app, headline and arrival within a minute");
Check(ToastDetails.Pick([new(5,"Chrome",arrival,chromeToast)],"Chrome",6,arrival,"")==null,"Notices without headline only match by ID");
var slackApp=new WatchedApp{Name="Slack",ProcessName="Slack",Launch="91750D7E.Slack_8she8kybcnzg4!Slack"};
var toolApp=new WatchedApp{Name="Verktyg",ProcessName="tool",Launch=@"C:\Program Files\Tool\tool.exe"};
Check(AppWatch.IsAppId(slackApp.Launch) && !AppWatch.IsAppId(toolApp.Launch) && !AppWatch.IsAppId(@"C:\a!b\x.exe"),"Packaged app IDs told apart from program paths");
Check(AppWatch.Missing([slackApp,toolApp],["slack","explorer"]).Single()==toolApp,"Running program (any case) is not started again");
Check(AppWatch.Missing([slackApp,toolApp],["explorer.exe"]).Count==2 && AppWatch.Missing([new WatchedApp{ProcessName="off",Launch="x!y",Enabled=false}],[]).Count==0,"Missing programs found; disabled entries never started");
Check(AppWatch.NormalizeProcessName(" Slack.EXE ")=="Slack" && AppWatch.Contains([slackApp],"slack.exe"),"Process names compared without .exe");
var watchSettings=new Settings{WatchIntervalMinutes=1,WatchedApps=[new(){ProcessName="a.exe",Launch="x!y"},new(){ProcessName=" ",Launch="x!y"},new(){ProcessName="b",Launch=""},null!]};
watchSettings.Validate();
Check(watchSettings.WatchedApps.Single() is {ProcessName:"a",Name:"a"} && watchSettings.WatchIntervalMinutes==AppWatch.MinIntervalMinutes,"Invalid watch entries dropped and interval clamped");
Check(new Settings().WatchIntervalMinutes==50,"Default watch interval is 50 minutes");
var schedule=new WatchSchedule(time.AddMinutes(2));
Check(!schedule.Due(time) && schedule.Due(time.AddMinutes(2)),"First watch check after startup delay");
schedule.Checked(time.AddMinutes(2),50);
Check(!schedule.Due(time.AddMinutes(51)) && schedule.Due(time.AddMinutes(52)),"Next watch check one interval later");
schedule.Reschedule(time.AddMinutes(10),20);Check(schedule.Next==time.AddMinutes(22),"Changed interval counts from latest check");
schedule.Reschedule(time.AddMinutes(40),20);Check(schedule.Next==time.AddMinutes(40),"Shortened interval never schedules in the past");
schedule.Checked(time.AddHours(8),50);Check(schedule.Next==time.AddHours(8).AddMinutes(50),"Check after sleep runs once, not as catch-up burst");
Check(SoundPaths.Normalize(@"C:\Program Files\WindowsApps\WindowsSoundNotifier.Local_0.5.7.1_x64__k7k1x9jrznyrg\sounds\mixkit-elevator-tone-2863.wav")==@"sounds\mixkit-elevator-tone-2863.wav","Bundled sound in an old package folder stored relative to the app");
Check(SoundPaths.Normalize(@"C:\Users\u\Music\egen.wav")==@"C:\Users\u\Music\egen.wav" && SoundPaths.Normalize(@"C:\Program Files\WindowsApps\Other.App_1.0_x64__x\sounds\a.wav").StartsWith(@"C:\") && SoundPaths.Normalize(@"sounds\a.wav")==@"sounds\a.wav" && SoundPaths.Normalize(null)=="","Own WAV files, other packages and relative paths unchanged");
var oldPaths=new Settings{Sound=@"C:\Program Files\WindowsApps\WindowsSoundNotifier.Local_0.5.2.0_x64__k\sounds\b.wav",Rules=[new(){AppId="a",Sound=@"C:\Program Files\WindowsApps\WindowsSoundNotifier.Local_0.3.2.0_x64__k\sounds\c.wav"}]};
oldPaths.Validate();Check(oldPaths.Sound==@"sounds\b.wav" && oldPaths.Rules[0].Sound==@"sounds\c.wav","Saved settings with old package paths repaired on load");
var since=new DateTimeOffset(2026,11,27,14,3,0,TimeSpan.FromHours(1)).ToFileTime();
var chromeUser=CameraCheck.InUse(@"C:#Program Files#Google#Chrome#Application#chrome.exe",true,since,0)!;
Check(chromeUser.ExePath==@"C:\Program Files\Google\Chrome\Application\chrome.exe" && chromeUser.ProcessName=="chrome" && chromeUser.IsBrowser && !chromeUser.Packaged && chromeUser.Since.ToFileTime()==since,"Camera registry entry for an ordinary program read as path");
var slackUser=CameraCheck.InUse("91750D7E.Slack_8she8kybcnzg4",false,since,0)!;
Check(slackUser.Packaged && slackUser.ExePath=="" && !slackUser.IsBrowser && CameraCheck.PackageName(slackUser.Id)=="Slack" && CameraCheck.PackageName("MSTeams_8wekyb3d8bbwe")=="MSTeams","Store app camera entry keeps package name");
Check(CameraCheck.InUse("x",false,since,since+10)==null && CameraCheck.InUse("x",false,0,0)==null && CameraCheck.InUse(" ",false,since,0)==null,"Finished or empty camera entries are not in use");
Check(CameraCheck.ClassifyTab("Meet – Standup – Mikrofonen spelar in")==TabMedia.Microphone && CameraCheck.TabTitle("Meet – Standup – Mikrofonen spelar in")=="Meet – Standup","Microphone tab recognised; title keeps its own dashes");
Check(CameraCheck.ClassifyTab("Meet – Standup – Kameran och mikrofonen spelar in")==TabMedia.Camera && CameraCheck.ClassifyTab("Zoom - Camera recording")==TabMedia.Camera && CameraCheck.ClassifyTab("Zoom - Camera or microphone recording")==TabMedia.Camera,"Camera tabs recognised in Swedish and English");
Check(CameraCheck.ClassifyTab("Bästa webbkamera 2026 - test")==TabMedia.None && CameraCheck.ClassifyTab("Kamera spelar in")==TabMedia.None && CameraCheck.ClassifyTab(null)==TabMedia.None && CameraCheck.TabTitle("Utan status")=="Utan status","Ordinary tab titles are not media state");
Check(CameraCheck.IsCaptureService("chrome.exe --type=utility --utility-sub-type=video_capture.mojom.VideoCaptureService --lang=sv") && !CameraCheck.IsCaptureService("chrome.exe --type=utility --utility-sub-type=audio.mojom.AudioService") && !CameraCheck.IsCaptureService(null),"Browser camera process told apart from other helpers");
Check(CameraCheck.IsCaptureService("Slack.exe --type=utility --utility-sub-type=video_capture.mojom.VideoCaptureService --lang=sv") && !CameraCheck.IsBrowser("msedgewebview2") && !CameraCheck.IsBrowser("slack"),"Electron app camera process recognised; WebView2 and Slack are not browsers with tabs");
Check(CameraCheck.ServiceLabel("chrome.exe","Google Chrome")=="Chrome" && CameraCheck.ServiceLabel("msedgewebview2","Microsoft Edge WebView2")=="WebView2 (Teams, Outlook m.fl.)" && CameraCheck.ServiceLabel("Slack.exe","Slack")=="Slack" && CameraCheck.ServiceLabel("claude.exe"," ")=="claude" && CameraCheck.ServiceLabel("Discord",null)=="Discord" && CameraCheck.IsAppService("Slack.exe") && !CameraCheck.IsAppService("msedge") && !CameraCheck.IsAppService("msedgewebview2.exe"),"Camera processes named after browser or app; apps told apart");
Check(CameraCheck.Diagnose([],[],[ProbeResult.Free],[],0).Text.Contains("i en app som Slack, avsluta appen helt"),"Free cameras advise quitting and starting a meeting app");
Check(CameraCheck.HasOpenedCamera(["ntdll.dll","MFKSPROXY.DLL"]) && !CameraCheck.HasOpenedCamera(["mfsensorgroup.dll","FrameServerClient.dll"]) && CameraCheck.IsSystemProcess("RuntimeBroker.exe") && !CameraCheck.IsSystemProcess("slack"),"Camera driver proxy marks processes that opened a camera");
Check(CameraCheck.IsVirtualCamera("Sonnys S21 (Windows Virtuell Kamera)") && !CameraCheck.IsVirtualCamera("FHD Camera"),"Virtual phone cameras are not probed");
Check(CameraCheck.ClassifyError(unchecked((int)0xA00F4243))==ProbeResult.Busy && CameraCheck.ClassifyError(unchecked((int)0x80070005))==ProbeResult.Denied && CameraCheck.ClassifyError(1)==ProbeResult.Failed,"Camera errors classified");
var verdict=CameraCheck.Diagnose([chromeUser,slackUser],["Google Chrome","Slack"],[ProbeResult.Busy],["Chrome"],0);
Check(verdict.Problem && verdict.Text.StartsWith("Kameran är upptagen. Slack använder den") && !verdict.Text.Contains("Chrome"),"Other app holding a busy camera named before browser tabs");
Check(CameraCheck.Diagnose([],[],[ProbeResult.Busy],["Chrome"],0).Text.StartsWith("Kameran är upptagen. En flik i Chrome") && CameraCheck.Diagnose([chromeUser],["Google Chrome"],[ProbeResult.Busy],[],0).Text.Contains("Starta om webbläsarnas kameraprocess".ToLowerInvariant()),"Busy camera points to the tab, or to the browser camera process when no tab shows it");
var shared=CameraCheck.Diagnose([],[],[ProbeResult.Free,ProbeResult.Free,ProbeResult.Skipped],["Chrome"],0);
Check(shared.Problem && shared.Text=="Kameran används av en flik i Chrome. Ska kameran användas någon annanstans: visa eller stäng fliken nedan.","Camera used by a tab is the finding even when the probed cameras give a picture (Windows log not updated)");
Check(CameraCheck.Diagnose([slackUser],["Slack"],[ProbeResult.Free],[],0).Text.StartsWith("Kameran används av Slack. Ska kameran användas någon annanstans: avsluta appen nedan."),"App using a shared camera is named with its action");
Check(CameraCheck.Diagnose([],[],[ProbeResult.Free,ProbeResult.Skipped],[],2) is {Problem:false,ShowSuspects:false} free && free.Text.StartsWith("Kamerorna är lediga och ger bild, och ingen app eller flik använder dem"),"Openable cameras without users point to the browser camera process");
Check(CameraCheck.Diagnose([],[],[ProbeResult.Busy,ProbeResult.Free],[],2) is {Problem:true,ShowSuspects:true} && !CameraCheck.Diagnose([],[],[ProbeResult.Busy],[],0).ShowSuspects && !CameraCheck.Diagnose([],[],[ProbeResult.Busy],["Chrome"],2).ShowSuspects,"Busy camera without app or tab lists possible apps");
Check(CameraCheck.Diagnose([],[],[],[],0).Text.StartsWith("Ingen kamera hittades") && CameraCheck.Diagnose([],[],[ProbeResult.Denied],[],0).Text.Contains("Tillåt") && CameraCheck.Diagnose([],[],[ProbeResult.Skipped],[],0).Text.Contains("virtuella") && CameraCheck.Diagnose([],[],[ProbeResult.Denied],["Chrome"],0).Text.StartsWith("En flik i Chrome använder kameran"),"Missing cameras, denied access and virtual-only cameras explained");
var hpBefore=new AudioEndpoint("{0.0.0.00000000}.{654128e9}","HP M24 (4- HD Audio Driver for Display Audio)");
var dellOnOldPort=new AudioEndpoint(hpBefore.Id,"DELL U3223QE (4- HD Audio Driver for Display Audio)");
var hpAfter=new AudioEndpoint("{0.0.0.00000000}.{538e92c9}","HP M24 (5- HD Audio Driver for Display Audio)");
var hpUsb=new AudioEndpoint("{0.0.0.00000000}.{92097884}","Högtalare (HP M24 USB Audio)");
Check(Speakers.Key(hpBefore.Name)=="HP M24 (HD Audio Driver for Display Audio)" && Speakers.Same(hpBefore.Name,hpAfter.Name) && !Speakers.Same(hpBefore.Name,hpUsb.Name) && Speakers.Key("3- Högtalare")=="Högtalare","Speaker name ignores the instance number Windows adds");
Check(Speakers.Resolve(hpBefore.Id,hpBefore.Name,[dellOnOldPort,hpUsb,hpAfter])==hpAfter,"After redocking the standard speaker is found by name under its new ID, not the monitor now on its old port");
Check(Speakers.Resolve(hpBefore.Id,hpBefore.Name,[dellOnOldPort,hpUsb]) is null && Speakers.Resolve(hpBefore.Id,hpBefore.Name,[]) is null,"Disconnected standard speaker plays nowhere rather than on another speaker");
Check(Speakers.Resolve(hpAfter.Id,hpBefore.Name,[hpBefore with{Id="other"},hpAfter])==hpAfter,"Two matching speakers: the saved ID decides");
Check(Speakers.Resolve(hpBefore.Id,"",[dellOnOldPort])==dellOnOldPort && Speakers.Resolve("","",[hpAfter]) is null,"Older settings without a speaker name keep the ID match");
var laptop=new AudioEndpoint("{0.0.0.00000000}.{laptop}","Högtalare (Realtek(R) Audio)");
var speakers=new Settings{DeviceId=hpBefore.Id,DeviceName=hpBefore.Name,FallbackDeviceId=laptop.Id,FallbackDeviceName=laptop.Name};
Check(Speakers.Choose(speakers,[laptop,dellOnOldPort,hpAfter]) is {Use:var docked,UsingFallback:false} && docked==hpAfter && speakers.DeviceId==hpAfter.Id,"Docked: standard speaker used and its new ID saved, even though the reserve is connected");
Check(Speakers.Choose(speakers,[laptop]) is {Use:var undocked,UsingFallback:true} && undocked==laptop && Speakers.Same(speakers.DeviceName,hpBefore.Name) && speakers.DeviceId==hpAfter.Id,"Undocked: reserve speaker used and the standard speaker is kept");
Check(Speakers.Choose(speakers,[laptop with{Id="new-laptop-id"}]).Use?.Id=="new-laptop-id" && speakers.FallbackDeviceId=="new-laptop-id","Reserve speaker also found again by name");
Check(Speakers.Choose(speakers,[dellOnOldPort with{Id=laptop.Id}]).Use is null,"Neither speaker connected: silent, not another speaker");
Check(Speakers.Choose(new Settings{DeviceId=hpBefore.Id,DeviceName=hpBefore.Name},[laptop]) is {Use:null,UsingFallback:false},"Without a reserve speaker a missing standard speaker stays silent");
try
{
 var path=Path.Combine(directory,"settings.json");var store=new SettingsStore(path);
 settings.DeviceId="stable-endpoint";settings.DeviceName=hpBefore.Name;settings.FallbackDeviceId=laptop.Id;settings.FallbackDeviceName=laptop.Name;settings.Sound="signal.wav";store.Save(settings);
 var loaded=store.Load();Check(loaded.DeviceId==settings.DeviceId && loaded.DeviceName==hpBefore.Name && loaded.FallbackDeviceId==laptop.Id && loaded.FallbackDeviceName==laptop.Name && loaded.Rules[0].Enabled,"Settings round trip retains standard and reserve speakers and rules");
 settings.Rules[0].RequireAcknowledgement=true;settings.Pending=reminders.Pending;store.Save(settings);
 loaded=store.Load();Check(loaded.Rules[0].RequireAcknowledgement && loaded.Pending.Single().Key==fresh.Key && Reminders.TakeDue(loaded,time.AddHours(1)).Count==0,"Pending cards and expired sound deadline survive restart");
 loaded.Pending.Add(new(){Key="x",AppId="y",Title=null!,Body=null!,Attribution=null!,Site=null!,Image=null!});loaded.Validate();Check(loaded.Pending[^1].Title=="" && loaded.Pending[^1].Body=="" && loaded.Pending[^1].Attribution=="" && loaded.Pending[^1].Site=="" && loaded.Pending[^1].Image=="","Older cards without text or details load safely");
 slackApp.Status="Startades 10:00";settings.WatchedApps=[slackApp];settings.WatchIntervalMinutes=30;store.Save(settings);
 loaded=store.Load();Check(loaded.WatchedApps.Single() is {Name:"Slack",ProcessName:"Slack",Launch:"91750D7E.Slack_8she8kybcnzg4!Slack",Enabled:true,Status:""} && loaded.WatchIntervalMinutes==30 && !File.ReadAllText(path).Contains("Startades"),"Watched programs saved; session status is not");
 File.WriteAllText(path,"{\"Version\":1,\"Rules\":[]}");loaded=store.Load();Check(loaded.Pending.Count==0 && loaded.WatchedApps.Count==0 && loaded.WatchIntervalMinutes==50 && loaded.DeviceName=="" && loaded.FallbackDeviceName=="","Existing settings migrate with no pending cards or watched programs");
 File.WriteAllText(path,"broken json");var recovered=store.Load();Check(store.Warning!=null && !recovered.UnknownEnabled && Directory.GetFiles(directory,"*.recovered-*").Length==1,"Corrupt settings preserved and safe defaults loaded");
 settings.Volume=500;settings.Rules[0].Volume=-10;settings.Validate();Check(settings.Volume==100 && settings.Rules[0].Volume==0,"Volume clamped safely");
 settings.Rules.Add(settings.Rules[0]);try{settings.Validate();throw new Exception("FAIL: duplicate rules accepted");}catch(InvalidDataException){passed++;Console.WriteLine("PASS: Duplicate app IDs rejected");}
 var blocked=Path.Combine(directory,"blocked");File.WriteAllText(blocked,"file");try{new SettingsStore(Path.Combine(blocked,"settings.json")).Save(new());throw new Exception("FAIL: I/O error swallowed");}catch(IOException){passed++;Console.WriteLine("PASS: Save errors surfaced");}
}
finally{Directory.Delete(directory,true);}
// Meeting recording
var rec=Path.Combine(Path.GetTempPath(),"WindowsSoundNotifier.Recording-"+Guid.NewGuid());Directory.CreateDirectory(rec);
try
{
 var wav=Path.Combine(rec,"a.wav");
 using(var w=new WavWriter(wav))
 {
  w.Write(Enumerable.Repeat(0.5f,16000).ToArray());w.Checkpoint();
  using var peek=new FileStream(wav,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);var head=new byte[46];peek.ReadExactly(head);
  Check(BitConverter.ToUInt32(head,40)==32000 && BitConverter.ToUInt32(head,4)==32036 && peek.Length==32044 && BitConverter.ToInt16(head,44)==16384 && w.Duration==TimeSpan.FromSeconds(1),"Recording is a valid WAV on disk while it is still being written");
  w.Write([2f,-2f]);
 }
 var bytes=File.ReadAllBytes(wav);
 Check(bytes.Length==32048 && BitConverter.ToInt16(bytes,32044)==short.MaxValue && BitConverter.ToInt16(bytes,32046)==-short.MaxValue && BitConverter.ToUInt32(bytes,40)==32004,"Samples beyond full scale are clipped and the header covers everything on close");
 var crashed=Path.Combine(rec,"Ljudinspelning pågår 2026-12-03 140000.wav");
 File.WriteAllBytes(crashed,[..WavWriter.Header(32000),..new byte[32000*90+1]]); // 89 s after the last checkpoint, and half a sample
 Check(WavWriter.Repair(crashed)==TimeSpan.FromSeconds(90) && new FileInfo(crashed).Length==44+32000*90 && BitConverter.ToUInt32(File.ReadAllBytes(crashed),40)==32000*90,"A file cut off by a crash is repaired to cover every whole sample on disk");
 var foreign=Path.Combine(rec,"x.wav");File.WriteAllBytes(foreign,new byte[100]);
 try{WavWriter.Repair(foreign);throw new Exception("FAIL: foreign file repaired");}catch(InvalidDataException){passed++;Console.WriteLine("PASS: Repair leaves files in another format alone");}
 var start=new DateTime(2026,12,3,14,0,0);
 Check(RecordingNames.InProgress(start)=="Ljudinspelning pågår 2026-12-03 140000.wav" && RecordingNames.Finished(start.AddMinutes(62).AddSeconds(5))=="Ljudinspelning 2026-12-03 150205.wav","Named by start while recording, by end time when finished (mp42txt's ID)");
 Check(RecordingNames.StartOf(crashed)==start && RecordingNames.IsInProgress(crashed) && !RecordingNames.IsInProgress("Ljudinspelning 2026-12-03 150205.wav") && RecordingNames.StartOf("Ljudinspelning 2026-12-03 150205.wav")==null,"Recordings in progress recognised by name");
 File.WriteAllBytes(Path.Combine(rec,"Ljudinspelning 2026-12-03 150205.wav"),[]);
 Check(Path.GetFileName(RecordingNames.Available(rec,"Ljudinspelning 2026-12-03 150205.wav"))=="Ljudinspelning 2026-12-03 150205 (2).wav","A taken name gets a number instead of being overwritten");
 Check(RecordingNames.Clock(TimeSpan.FromSeconds(3725))=="1:02:05","Length shown as h:mm:ss");
 var q=new SampleQueue(4);q.Write([1,2,3]);q.Write([4,5]);var into=new float[5];
 Check(q.AddTo(into)==4 && into.SequenceEqual([2f,3,4,5,0]),"A full queue keeps the newest samples, in order across the wrap");
 q.Write([1,1]);var sum=new float[]{1,1,1};Check(q.AddTo(sum)==2 && sum.SequenceEqual([2f,2,1]) && q.Count==0,"Sources are mixed by adding onto each other");
 var src=new MixSource(3,6);
 src.Queue.Write([1,1]);var block=new float[2];src.MixInto(block);
 Check(block.All(v=>v==0) && src.Buffering,"A source is silent until its buffer is filled");
 src.Queue.Write([1,1]);block=new float[2];src.MixInto(block);
 Check(block.All(v=>v==1) && !src.Buffering && src.Queue.Count==2,"A filled source plays and keeps the rest buffered");
 block=new float[3];src.MixInto(block);
 Check(block.SequenceEqual([1f,1,0]) && src.Buffering,"A source that runs dry gives silence and refills before playing again");
 src.Queue.Write(Enumerable.Repeat(1f,10).ToArray());block=new float[1];src.MixInto(block);
 Check(src.Queue.Count==3,"A backlog over the limit is cut back to the normal buffer");
 var clock=new RecordingClock(TimeSpan.FromSeconds(10));
 Check(clock.Due(TimeSpan.FromSeconds(1),out _)==16000 && clock.Due(TimeSpan.FromSeconds(1.5),out _)==8000 && clock.Due(TimeSpan.FromSeconds(1.5),out _)==0,"The clock hands out exactly the samples due");
 Check(clock.Due(TimeSpan.FromMinutes(5),out var gap)==0 && gap>TimeSpan.FromMinutes(4) && clock.Due(TimeSpan.FromSeconds(301),out _)==16000 && clock.Skipped==gap,"Sleep is skipped, not written as minutes of silence");
 var headset=new AudioEndpoint("{1}.{headset}","Headset Microphone (Plantronics Blackwire 3220 Series)");var array=new AudioEndpoint("{1}.{array}","Microphone Array (Intel® Smart Sound Technology for Digital Microphones)");
 Check(RecordingMicrophone.Choose("","",[headset,array],array) is {Use:var d,ChosenMissing:false} && d==array,"Default: Windows' default microphone");
 Check(RecordingMicrophone.Choose("old-id",headset.Name,[array,headset],array) is {Use:var h,ChosenMissing:false} && h==headset,"A chosen microphone is found again by name under a new ID");
 Check(RecordingMicrophone.Choose(headset.Id,headset.Name,[array],array) is {Use:var a,ChosenMissing:true} && a==array,"Chosen microphone unplugged: Windows' default one records instead, and it is flagged");
 Check(RecordingMicrophone.Choose(RecordingMicrophone.None,"",[headset],headset).Use==null,"No microphone when switched off");
 var rs=new SettingsStore(Path.Combine(rec,"settings.json"));
 rs.Save(new Settings{RecordingFolder=@"D:\Möten",RecordingMicrophoneId=headset.Id,RecordingMicrophoneName=headset.Name,RecordingIndicatorX=10,RecordingIndicatorY=20,ActiveRecording=crashed});
 var back=rs.Load();Check(back.RecordingFolder==@"D:\Möten" && back.RecordingMicrophoneName==headset.Name && back.RecordingIndicatorX==10 && back.RecordingIndicatorY==20 && back.ActiveRecording==crashed,"Recording settings saved, including the file in progress");
 File.WriteAllText(Path.Combine(rec,"settings.json"),"{\"Version\":1,\"Rules\":[],\"RecordingFolder\":null}");back=rs.Load();
 Check(back.RecordingFolder=="" && back.RecordingMicrophoneId=="" && back.ActiveRecording=="" && back.RecordingIndicatorX==null && RecordingNames.Folder(back).EndsWith(@"\Skärminspelningar"),"Older settings get the default folder and Windows' default microphone");
}
finally{Directory.Delete(rec,true);}
Console.WriteLine($"{passed} tests passed.");

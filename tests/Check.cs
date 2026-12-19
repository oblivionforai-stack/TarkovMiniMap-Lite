using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using TarkovMiniMap;
class Check {
    static OverlayForm form;
    static BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static object Get(string name) { return typeof(OverlayForm).GetField(name,Flags).GetValue(form); }
    static object Invoke(string name, params object[] args) { return typeof(OverlayForm).GetMethod(name,Flags).Invoke(form,args); }
    static void Verify(bool condition, string test) {if(!condition) throw new Exception("FAIL "+test);}
    static void WaitFor(Func<bool> ok) {
        Stopwatch sw=Stopwatch.StartNew();
        while(!ok() && sw.ElapsedMilliseconds<4500) { Application.DoEvents(); Thread.Sleep(1); }
        Verify(ok(),"watcher timeout");
    }
    static string Name(int x) {return "2026-12-01[10-10]_"+x+".00, 1.02, -126.40_-0.03824, 0.30020, -0.01356, -0.95301_10.73 (0).png";}
    static string Key() {return ((MapEntry)Get("_map")).Key;}
    static void Spin(int ms) {
        Stopwatch sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<ms){ Application.DoEvents(); Thread.Sleep(2); }
    }
    static void Replay(string[] args, string root, string tmp, string log, Config cfg, Action draw, Bitmap bmp) {
        var lines=args.Length>1 ? File.ReadAllLines(args[1]) : new [] {
            "2026-11-30 14:02:02.718|Info|application|scene preset path:maps/rezerv_base_preset.bundle",
            "2026-11-30 14:08:04.688|Info|application|scene preset path:maps/shoreline_preset.bundle"
        };
        var tail=(LogTailer)Get("_logs");
        Verify(tail.Watching && !(bool)Get("_haveShot"),"watching, no screenshot");
        string[] expected={"reserve","shoreline"};
        for(int i=0;i<2;i++) {
            Stopwatch elapsed=Stopwatch.StartNew();
            File.AppendAllText(log,lines[i]+"\r\n");
            WaitFor(()=>Key()==expected[i]);
            Verify((bool)Get("_browse") && !(bool)Get("_haveShot"),"overview, no dot");
            Console.WriteLine("log-only {0}: {1}ms",Key(),elapsed.ElapsedMilliseconds);
            draw();
            bmp.Save(Path.Combine(root,expected[i]+"-preview.png"));
        }
        using(var menu=(ContextMenuStrip)Invoke("BuildMenu")) {
            ((ToolStripMenuItem)menu.Items[1]).DropDownItems[2].PerformClick();
        }
        Verify(Key()=="customs" && cfg.AutoDetectMap && cfg.ForcedMap=="","temporary map");
        File.AppendAllText(log,"profileStatus: 'Status: Busy, Location: Shoreline, '\n");
        Spin(350);
        Verify(Key()=="customs","duplicate confirmation");
        File.AppendAllText(log,"scene preset path:maps/woods_pre");
        Spin(350); Verify(Key()=="customs","incomplete scene");
        File.AppendAllText(log,"set.bundle\n");
        WaitFor(()=>Key()=="woods");
        File.WriteAllText(Path.Combine(tmp,Name(7)),"");
        WaitFor(()=>(bool)Get("_haveShot")); Verify(!(bool)Get("_browse"),"shot follows");
        File.AppendAllText(log,"scene preset path:maps/woods_preset.bundle\n");
        WaitFor(()=>!(bool)Get("_haveShot")); Verify((bool)Get("_browse"),"same map new raid");
        string next=Path.Combine(tmp,"log_2026.12.16_9-05-14_1.0");
        Directory.CreateDirectory(next);
        log=Path.Combine(next,"2026.12.16_9-05-14_1.0 application_000.log");
        File.WriteAllText(log,"profileStatus: 'Status: Busy, Location: TarkovStreets, '\n");
        WaitFor(()=>Key()=="streets-of-tarkov");
        File.AppendAllText(log,"scene preset path:maps/laboratory_preset.bundle\n");
        WaitFor(()=>(bool)Get("_unsupported"));
        File.WriteAllText(log,"scene preset path:maps/customs_preset.bundle\n");
        WaitFor(()=>Key()=="customs"); Verify(!(bool)Get("_unsupported"),"truncation recovery");
        using(var menu=(ContextMenuStrip)Invoke("BuildMenu")) menu.Items[2].PerformClick();
        File.AppendAllText(log,"scene preset path:maps/city_preset.bundle\n");
        Spin(350); Verify(Key()=="customs" && !tail.Watching && !cfg.AutoDetectMap,"explicit lock");
        using(var menu=(ContextMenuStrip)Invoke("BuildMenu")) menu.Items[2].PerformClick();
        Verify(Key()=="streets-of-tarkov" && tail.Watching && cfg.AutoDetectMap,"re-enable");
        string rotated=log.Replace("_000.log","_001.log");
        File.WriteAllText(rotated,"scene preset path:maps/shopping_mall.bundle\n");
        WaitFor(()=>Key()=="interchange");
        using(var stream=new FileStream(rotated,FileMode.Append,FileAccess.Write,FileShare.ReadWrite))
        using(var writer=new StreamWriter(stream)) {
            writer.WriteLine("scene preset path:maps/factory_night_preset.bundle");
            writer.Flush();
            WaitFor(()=>Key()=="factory");
        }
        Console.WriteLine("PASS temporary, partial line, same map, restart, Location, unsupported, truncate, toggle, rotation, open writer");
        if(args.Length>2) {
            int count=0;
            foreach(string row in File.ReadAllLines(args[2])) {
                int sep=row.IndexOf('|');
                string key=row.Substring(0,sep);
                long n=tail.SceneNumber;
                File.AppendAllText(rotated,row.Substring(sep+1)+"\n");
                WaitFor(()=>tail.SceneNumber>n);
                Verify(Key()==key && tail.SceneTime!=DateTime.MinValue && !(bool)Get("_unsupported"),key);
                draw();
                count++;
            }
            Console.WriteLine("PASS real scene records: "+count);
        }
    }
    [STAThread] static int Main(string[] args) {
        try { Run(args);return 0; } catch(Exception ex) { Console.WriteLine(ex); return 1; }
        finally {if(form!=null) form.Close();}
    }
    static void Run(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string tmp=Path.Combine(root,Guid.NewGuid().ToString("N"));
        string logs=Path.Combine(tmp,"log_2026");
        Directory.CreateDirectory(logs);
        string log=Path.Combine(logs,"demo application_000.log");
        string scene="scene preset path:maps/";
        bool replay=args.Length>0 && args[0]=="replay";
        if(replay) {
            logs=Path.Combine(tmp,"log_2026.11.30_14-00-52_1.3.5.1.48982");
            Directory.CreateDirectory(logs);
            log=Path.Combine(logs,"2026.11.30_14-00-52_1.3.5.1.48982 application_000.log");
        }
        File.WriteAllText(log,replay ? "" : scene+"shoreline_preset.bundle\n");
        string first=Path.Combine(tmp,Name(-114));
        if(!replay) {
            File.WriteAllText(first,"");
            File.SetLastWriteTimeUtc(first,DateTime.UtcNow.AddDays(-1));
        }
        Config cfg=new Config {ScreenshotsDir=tmp, LogsDir=tmp, SizePercent=18, Opacity=80,ShowOnlyInGame=false, Zoom=0.35f, ShowQuests=true, ShowLabels=true, AutoDetectMap=true,RotateWithHeading=false, LastMap="shoreline",Debug=false};
        bool local = args.Length>0 && args[0]=="local";
        if(local) {
            cfg=Config.Load(Path.Combine(root,"minimap.ini"));
            Console.WriteLine("screenshots exist={0}, logs exist={1}",Directory.Exists(cfg.ScreenshotsDir),Directory.Exists(cfg.LogsDir));
        }
        MapSet maps=MapSet.Load(root);
        Stopwatch t=Stopwatch.StartNew();
        form=new OverlayForm(cfg,maps,Path.Combine(tmp,"test.ini"));
        IntPtr handle=form.Handle;
        form.ClientSize=new Size(259,259);
        using(var bmp=new Bitmap(259,259))
        using(var g=Graphics.FromImage(bmp)) {
            var paint=new PaintEventArgs(g,form.ClientRectangle);
            Action draw=()=>Invoke("OnPaint",paint);
            if(replay) {Replay(args,root,tmp,log,cfg,draw,bmp);return;}
            draw();
            if(local) {
                Console.WriteLine("map={0}, have shot={1}, stamp={2}",((MapEntry)Get("_map")).Key,Get("_haveShot"),Get("_shotStamp"));
                bmp.Save(Path.Combine(root,"local.png"));
                using(var menu=(ContextMenuStrip)Invoke("BuildMenu")) Verify(menu.Items.Count>10,"menu");
                return;
            }
            long startup=t.ElapsedMilliseconds;
            MapEntry m=maps.Get("shoreline");
            Verify(m.Image!=null,"first frame");
            t.Restart();
            for(int i=0;i<50;i++) draw();
            double render=t.Elapsed.TotalMilliseconds/50;
            var p=Process.GetCurrentProcess();
            Console.WriteLine("first frame {0}ms, render {1:F3}ms, bitmap {2}x{3}, WS {4:F2} MiB, private {5:F2} MiB",startup,render,m.Image.Width,m.Image.Height,p.WorkingSet64/1048576.0,p.PrivateMemorySize64/1048576.0);
            if(args.Length>0 && args[0]=="full") bmp.Save(Path.Combine(root,"full.png"));
            t.Restart();
            File.WriteAllText(Path.Combine(tmp,Name(120)),"");
            WaitFor(()=> (double)Get("_x")==120);
            draw();
            Console.WriteLine("create to frame {0:F1}ms",t.Elapsed.TotalMilliseconds);
            if(args.Length>0 && args[0]=="idle") {
                using(var timer = new System.Windows.Forms.Timer()) {
                    timer.Interval=6100;
                    timer.Tick+=(sender,e)=>{timer.Stop();Application.ExitThread();};
                    timer.Start();
                    TimeSpan initial=p.TotalProcessorTime;
                    Application.Run();
                    p.Refresh();
                    Console.WriteLine("idle 6100ms, CPU {0}ms",(p.TotalProcessorTime-initial).TotalMilliseconds);
                }
            }
            if(args.Length>0 && args[0]=="full") {
                Verify(m.Image.Width==1024,"half resolution");
                Verify(maps.Maps.Count==11,"maps");
                cfg.Zoom=1.1f; draw(); Verify(m.Image.Width==2048,"full resolution");
                cfg.Zoom=0.35f;draw();
                for(int i=0;i<15;i++) File.WriteAllText(Path.Combine(tmp,"test"+i+".png"),"");
                Invoke("ReloadFromDisk");
                Verify((bool)Get("_haveShot") && (double)Get("_x")==120,"startup skips junk");
                File.AppendAllText(log,scene+"factory_night_preset.bundle\n");
                form.BrowseWholeMap();
                string staged=Path.Combine(tmp,"rename.tmp");
                File.WriteAllText(staged,"");
                File.Move(staged,Path.Combine(tmp,Name(29)));
                WaitFor(()=>(double)Get("_x")==29);
                Verify(!(bool)Get("_browse") && ((MapEntry)Get("_map")).Key=="factory","rename/autoswitch");
                draw(); Verify(m.Image==null,"old map disposed");
                form.LocateTask("6abb7e59dcebb0efbc0fda7b","test");
                Verify(((MapEntry)Get("_map")).Key=="customs","task focus");
                File.WriteAllText(Path.Combine(tmp,Name(30)),"");
                WaitFor(()=>(double)Get("_x")==30);
                Verify(((MapEntry)Get("_map")).Key=="factory","return to tracking");
                File.AppendAllText(log,scene+"laboratory_preset.bundle\n");
                Invoke("PollLogs"); Verify((bool)Get("_unsupported"),"unsupported");
                File.AppendAllText(log,scene+"labyrinth_preset.bun");
                Invoke("PollLogs"); Verify((bool)Get("_unsupported"),"partial line");
                File.AppendAllText(log,"dle\n");
                Invoke("PollLogs"); Verify(((MapEntry)Get("_map")).Key=="the-labyrinth","labyrinth");
                foreach(MapEntry entry in maps.Maps) {
                    Invoke("SetMap",entry.Key);form.BrowseWholeMap();draw();
                    Verify(entry.Image!=null,entry.Key);
                }
                ShotName.Shot shot;
                Verify(ShotName.TryParse("a_1,2,-3_0.353553,0.612372,-0.353553,0.612372_x.png",out shot) && Math.Abs(ShotName.YawDeg(shot)-90)<0.01,"yaw with pitch");
                Verify(!ShotName.TryParse("a_1,2,3_0,0,0,0_x.png",out shot),"zero quaternion");
                Verify(!ShotName.TryParse("a_NaN,2,3_0,0,0,1_x.png",out shot),"bad number");
                Verify(TaskDb.Load(Path.Combine(root,"tasks.tsv")).Items.Count>500,"tasks");
                int valid=0,total=0;
                if(args.Length>1) foreach(string f in Directory.EnumerateFiles(args[1],"*.png")) {
                    total++; if(ShotName.TryParse(Path.GetFileName(f),out shot)) valid++;
                    else Console.WriteLine("skip "+Path.GetFileName(f));
                }
                Console.WriteLine("PASS, filenames {0}/{1}",valid,total);
            }
        }
    }
}


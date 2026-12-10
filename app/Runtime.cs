using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class Runtime : IDisposable {
    internal const string Model = @"C:\Users\Elidyne\Desktop\gobbonet\models\google_gemma-4-26B-A4B-it-Q4_K_S.gguf";
    internal static readonly string Report = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "Shack-Report.txt"));
    static readonly object logLock = new object();
    readonly object gate = new object();
    Process server;
    bool closed;
    string url;
    readonly string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShackClassroom", "runtime-b11887");
    volatile bool keepStartupLog=true;
    readonly List<string> tail = new List<string>();
    internal static void Log(string line) {
        lock(logLock) File.AppendAllText(Report, DateTime.Now.ToString("HH:mm:ss") + " " + line.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%") + Environment.NewLine);
    }
    static WebClient Client() {
        var w = new WebClient(); w.Headers["User-Agent"]="Shack-Classroom/1.0"; return w;
    }
    static string Locate(string directory) {
        if (!Directory.Exists(directory)) return null;
        foreach(string path in Directory.GetFiles(directory,"llama-server.exe",SearchOption.AllDirectories)) return path;
        return null;
    }
    string Dependency(Action<string> status) {
        string exe = Locate(cache);
        if(exe!=null) return exe;
        var candidates = new List<string>(); candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
        foreach(string folder in candidates) {
            if(string.IsNullOrWhiteSpace(folder)) continue;
            try { string p=Path.Combine(folder.Trim().Trim('"'),"llama-server.exe"); if(Path.IsPathRooted(p) && File.Exists(p)) return p; } catch(ArgumentException) {}
        }
        status("Fetching the official Windows CPU runtime (first launch)...");
        string parent=Path.GetDirectoryName(cache);
        Directory.CreateDirectory(parent);
        string temp=Path.Combine(parent,"setup-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using(var w=Client()) {
                const string package="llama-b11887-bin-win-cpu-x64.zip";
                const string expected="sha256:cf6a48560e0c32baf875f0b84ac578b111e16115ccf2382836489b5e268809c4";
                Log("Downloading "+package+" "+expected);
                string zip=Path.Combine(temp,"runtime.zip");
                w.DownloadFile("https://github.com/ggml-org/llama.cpp/releases/download/b11887/"+package,zip);
                using(var f=File.OpenRead(zip)) using(var h=SHA256.Create()) {
                    string digest="sha256:"+BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();
                    if(!digest.Equals(expected,StringComparison.OrdinalIgnoreCase)) throw new Exception("Runtime checksum mismatch.");
                }
                string stage=Path.Combine(temp,"files");
                ZipFile.ExtractToDirectory(zip,stage);
                if(Locate(stage)==null) throw new Exception("Missing llama-server.exe inside runtime ZIP.");
                Directory.Move(stage,cache);
            }
        } finally {try {Directory.Delete(temp,true);} catch(IOException) {}}
        return Locate(cache);
    }
    internal void Start(Action<string> status) {
        Log("Windows "+Environment.OSVersion+"; process x64="+Environment.Is64BitProcess+"; logical CPUs="+Environment.ProcessorCount);
        long ram; if(GetPhysicallyInstalledSystemMemory(out ram)) Log("Installed RAM MiB="+(ram/1024));
        using(var m=File.OpenRead(Model)) {
            var magic=new byte[4]; if(m.Read(magic,0,4)!=4 || Encoding.ASCII.GetString(magic)!="GGUF") throw new Exception("Configured model file does not have a GGUF header.");
            Log("Model "+Path.GetFileName(Model)+" bytes="+m.Length);
        }
        string exe=Dependency(status);
        Log("Runtime "+exe+"; file version "+FileVersionInfo.GetVersionInfo(exe).FileVersion);
        var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();int port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
        url="http://127.0.0.1:"+port;
        var info=new ProcessStartInfo(exe,"-m \""+Model+"\" --alias shack --host 127.0.0.1 --port "+port+" -c 2048 -np 1 -ngl 0");
        info.UseShellExecute=false;info.CreateNoWindow=true;info.RedirectStandardError=true;info.RedirectStandardOutput=true;info.WorkingDirectory=Path.GetDirectoryName(exe);
        var p=new Process();p.StartInfo=info;
        DataReceivedEventHandler record=delegate(object sender,DataReceivedEventArgs e){if(keepStartupLog && e.Data!=null) lock(tail){tail.Add(e.Data);if(tail.Count>28) tail.RemoveAt(0);}};
        p.ErrorDataReceived+=record;p.OutputDataReceived+=record;
        status("Loading Gemma 4 into memory. You can explore the room.");
        lock(gate) {
            if(closed) throw new OperationCanceledException();
            p.Start();server=p;p.BeginErrorReadLine();p.BeginOutputReadLine();
        }
        var clock=Stopwatch.StartNew();
        while(clock.Elapsed.TotalMinutes<10) {
            lock(gate) if(closed) throw new OperationCanceledException();
            if(p.HasExited) throw new Exception("llama-server exited with code "+p.ExitCode+Environment.NewLine+Tail());
            try {
                var req=(HttpWebRequest)WebRequest.Create(url+"/health");req.Proxy=null;req.Timeout=1800;
                using(var r=req.GetResponse()) {if(p.HasExited) throw new Exception("Runtime exited before readiness.");break;}
            } catch(WebException ex) {if(ex.Response!=null) ex.Response.Close();}
            Thread.Sleep(500);
        }
        if(clock.Elapsed.TotalMinutes>=10) throw new Exception("Runtime startup timed out. "+Tail());
        Log("Runtime ready after "+clock.ElapsedMilliseconds+" ms. Context 2048; CPU backend; one slot.");
        // Release startup diagnostics before any user messages reach the server.
        keepStartupLog=false;
    }
    // The server's working set in bytes (0 when it isn't running), for the report.
    internal long ServerMemory {
        get {
            lock(gate) {
                try { if(server!=null && !server.HasExited) { server.Refresh(); return server.WorkingSet64; } }
                catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
                return 0;
            }
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out long kib);
    string Tail(){ lock(tail) return string.Join(Environment.NewLine,tail.ToArray()); }
    internal sealed class Message {public string role {get;set;} public string content {get;set;} public Message(){} public Message(string r,string c){role=r;content=c;} }
    sealed class Choice {public Message message {get;set;} }
    sealed class Completion {public Choice[] choices {get;set;} }
    internal string Reply(List<Message> messages,CancellationToken cancel) {
        var serializer=new JavaScriptSerializer();
        byte[] body=Encoding.UTF8.GetBytes(serializer.Serialize(new {model="shack",messages=messages,max_tokens=160,temperature=0.65,stream=false,chat_template_kwargs=new {enable_thinking=false}}));
        var req=(HttpWebRequest)WebRequest.Create(url+"/v1/chat/completions");req.Proxy=null;req.Method="POST";req.ContentType="application/json";req.Timeout=180000;req.ReadWriteTimeout=180000;
        var clock=Stopwatch.StartNew();
        using(cancel.Register(req.Abort)) {
            cancel.ThrowIfCancellationRequested();
            using(var w=req.GetRequestStream()) w.Write(body,0,body.Length);
            using(var r=req.GetResponse()) using(var reader=new StreamReader(r.GetResponseStream())) {
                var answer=serializer.Deserialize<Completion>(reader.ReadToEnd());
                if(answer==null || answer.choices==null || answer.choices.Length==0 || answer.choices[0].message==null || string.IsNullOrWhiteSpace(answer.choices[0].message.content)) throw new Exception("Model returned no visible reply.");
                Log("Dialogue completed in "+clock.ElapsedMilliseconds+" ms.");
                return answer.choices[0].message.content.Trim();
            }
        }
    }
    internal void SmokeTest(){
        var probe=new List<Message>{new Message("user","What color is a blue lantern? Answer in just one word.")};
        string answer=Reply(probe,CancellationToken.None);
        Log("Inference probe returned "+answer.Length+" visible characters.");
    }
    public void Dispose(){lock(gate){closed=true;try{if(server!=null && !server.HasExited){server.Kill();server.WaitForExit(3000);}}catch(InvalidOperationException){}}}
}

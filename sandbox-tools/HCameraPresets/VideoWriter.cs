using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace KKModKit.HCameraPresets
{
    // Worker owns the pipe and all file I/O. No Unity calls or blocking
    // writes on the render thread, even when the encoder falls behind.
    internal sealed class VideoWriter
    {
        private sealed class Frame
        {
            internal int Slot;
            internal byte[] Pixels;
            internal string Data;
        }
        internal readonly int Width,Height,Fps,Seconds;
        internal readonly string Output;
        private readonly Queue<Frame> pending=new Queue<Frame>();
        private readonly Thread worker;
        private readonly Process process=new Process();
        private int length=-1;
        private readonly int frameBytes;
        internal volatile bool Ready,Done;
        internal string Error;
        internal int Frames,Repeated;
        private string diagnostic;

        internal VideoWriter(string exe,string path,int width,int height,int fps,int seconds,bool presented)
        {
            frameBytes=width*height*(presented?4:3);
            Width=width; Height=height; Fps=fps; Seconds=seconds; Output=path;
            process.StartInfo=new ProcessStartInfo {
                FileName=exe, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardError=true,
                Arguments=string.Format(CultureInfo.InvariantCulture,
                    "-hide_banner -loglevel error -nostats -n -f rawvideo -pix_fmt {4} -s {0}x{1} -r {2} -i pipe:0 "+
                    "-vf trim=start_frame=1,setpts=PTS-STARTPTS,vflip -an -c:v libx264 -preset veryfast -crf 18 -threads 3 -pix_fmt yuv420p -movflags +faststart \"{3}.part.mp4\"",
                    width,height,fps,path,presented?"bgra":"rgb24")
            };
            worker=new Thread(Encode){IsBackground=true,Name="HCamera MP4"};
            worker.Start();
        }

        internal bool HasRoom {get {lock(pending)return pending.Count<3;}}
        internal void Push(int slot,byte[] bytes,string data)
        {
            if(bytes.Length!=frameBytes)throw new InvalidDataException("Unexpected RGB length");
            lock(pending)
            {
                if(Done || length>=0)return;
                pending.Enqueue(new Frame{Slot=slot,Pixels=bytes,Data=data});
                Monitor.Pulse(pending);
            }
        }

        internal void Finish(float elapsed)
        {
            lock(pending)
            {
                length=Math.Min(Seconds*Fps,(int)Math.Ceiling(elapsed*Fps));
                Monitor.Pulse(pending);
            }
        }

        private void Write(Stream pipe,StreamWriter csv,Frame frame)
        {
            pipe.Write(frame.Pixels,0,frame.Pixels.Length);
            bool repeat=Frames!=frame.Slot;
            csv.WriteLine(Frames+","+(Frames/(double)Fps).ToString("F5",CultureInfo.InvariantCulture)+","+
                (repeat?"1,":"0,")+frame.Data);
            Frames++;
            if(repeat)Repeated++;
        }

        private void Encode()
        {
            string movie=Output+".part.mp4", table=Output+".part.csv";
            try
            {
                process.Start();
                process.ErrorDataReceived+=(sender,e)=>{if(!string.IsNullOrEmpty(e.Data))diagnostic=e.Data;};
                process.BeginErrorReadLine();
                using(var csv=new StreamWriter(table,false,new UTF8Encoding(false)))
                using(var pipe=process.StandardInput.BaseStream)
                {
                    csv.WriteLine("frame,video_s,held,unity_frame,capture_s,delta_s,action_id,action,stage,x,y,z,pitch,yaw,roll,fov");
                    // Block only this worker until the decoder accepts a complete
                    // frame. trim removes the warm-up frame from the actual clip.
                    var black=new byte[65536];
                    for(int left=frameBytes;left>0;left-=black.Length)
                        pipe.Write(black,0,Math.Min(left,black.Length));
                    pipe.Flush();
                    Ready=true;
                    Frame last=null;
                    while(true)
                    {
                        Frame current;
                        lock(pending)
                        {
                            while(pending.Count==0 && length<0) Monitor.Wait(pending);
                            if(pending.Count==0)break;
                            current=pending.Dequeue();
                        }
                        while(Frames<current.Slot)Write(pipe,csv,last??current);
                        Write(pipe,csv,current);
                        last=current;
                    }
                    if(last==null)throw new InvalidDataException("No frames captured");
                    while(Frames<length)Write(pipe,csv,last);
                }
                if(!process.WaitForExit(15000))throw new TimeoutException("FFmpeg did not finish");
                if(process.ExitCode!=0 || !File.Exists(movie) || new FileInfo(movie).Length==0)
                    throw new IOException("FFmpeg exit "+process.ExitCode);
                File.Move(table,Output+".csv");
                File.Move(movie,Output+".mp4");
            }
            catch(Exception e)
            {
                Error=e.Message+" "+diagnostic;
                Kill();
                try {File.Delete(movie);File.Delete(table);} catch(IOException){} catch(UnauthorizedAccessException){}
            }
            finally {process.Dispose(); Done=true;}
        }

        internal void Kill()
        {
            try {if(!process.HasExited)process.Kill();} catch(Exception){}
        }

        internal void Shutdown()
        {
            if(!worker.Join(3500))Kill();
        }
    }
}

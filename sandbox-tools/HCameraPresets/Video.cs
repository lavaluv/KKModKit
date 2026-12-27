using System;
using System.Collections;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using Process=System.Diagnostics.Process;

namespace KKModKit.HCameraPresets
{
    public sealed partial class Plugin
    {
        private ConfigEntry<int> seconds,fps;
        private ConfigEntry<KeyboardShortcut> recordKey;
        private ConfigEntry<string> executable;
        private VideoWriter encoder;
        private Texture2D pixels;
        private ConfigEntry<bool> postProcessing;
        private PresentedWindow window;
        private bool shooting;

        private IEnumerator Screenshot()
        {
            if(shooting || recording || book==null)yield break;
            shooting=true;
            // Let a clean frame reach the swap chain before PrintWindow.
            yield return null;
            yield return new WaitForEndOfFrame();
            yield return null;
            Texture2D shot=null;
            try
            {
                if(book==null || !CameraNow())yield break;
                int w=Screen.width,h=Screen.height;
                if(w<1 || h<1 || (long)w*h>16777216)throw new InvalidOperationException("Invalid resolution");
                using(var source=new PresentedWindow(w,h))
                {
                    var bgra=source.Read();
                    for(int i=0;i<bgra.Length;i+=4)
                    {
                        byte blue=bgra[i];bgra[i]=bgra[i+2];bgra[i+2]=blue;bgra[i+3]=255;
                    }
                    shot=new Texture2D(w,h,TextureFormat.RGBA32,false);
                    shot.LoadRawTextureData(bgra);
                    Directory.CreateDirectory(Videos);
                    var path=Path.Combine(Videos,"HCam_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff",CultureInfo.InvariantCulture)+".png");
                    File.WriteAllBytes(path,shot.EncodeToPNG());
                    Logger.LogInfo("Screenshot "+path);
                    Notice("PNG saved");
                }
            }
            catch(Exception e){Logger.LogWarning("Screenshot: "+e.Message);Notice("PNG failed");}
            finally {if(shot)Destroy(shot);shooting=false;}
        }
        private bool recording,arming;
        private float started,deadline;
        private int nextFrame;
        private string Videos => Path.Combine(Path.GetDirectoryName(file),"Videos");

        private void ConfigureVideo()
        {
            postProcessing=Config.Bind("Video","PostProcessing",true,"Capture the presented game window including post-processing. Disable for Unity RGB capture.");
            seconds=Config.Bind("Video","Seconds",10,new ConfigDescription("Maximum duration per clip.",
                new AcceptableValueRange<int>(1,120)));
            fps=Config.Bind("Video","FPS",30,new ConfigDescription("Real-time sample rate. Reduce if readback is expensive.",
                new AcceptableValueRange<int>(5,60)));
            recordKey=Config.Bind("Video","Record",new KeyboardShortcut(KeyCode.R,KeyCode.LeftControl,KeyCode.LeftShift),
                "Start or stop while camera presets are open. The panel hides during capture.");
            executable=Config.Bind("Video","FFmpeg","","Absolute path to ffmpeg.exe. Empty checks the workspace encoder and then VideoExport.");
        }

        private void OpenVideos()
        {
            try { Directory.CreateDirectory(Videos); Process.Start(Videos); }
            catch(Exception e){Logger.LogWarning(e.Message); Notice("Folder failed");}
        }

        private string FindEncoder()
        {
            if(!string.IsNullOrEmpty(executable.Value))
                return Path.IsPathRooted(executable.Value) && File.Exists(executable.Value) ? executable.Value : null;
            var local=Path.GetFullPath(Path.Combine(Paths.GameRootPath,@"..\..\.tools\ffmpeg\ffmpeg.exe"));
            if(File.Exists(local))return local;
            var folder=Path.Combine(Path.Combine(Paths.PluginPath,"VideoExport"),"ffmpeg");
            foreach(string name in new[]{"ffmpeg-64.exe","ffmpeg.exe"})
            {
                var path=Path.Combine(folder,name);
                if(File.Exists(path))return path;
            }
            return null;
        }

        private void StartVideo()
        {
            if(shooting || encoder!=null || book==null || !CameraNow())return;
            try
            {
                string exe=FindEncoder();
                if(exe==null){Notice("FFmpeg missing");Logger.LogWarning("Set Video / FFmpeg to an installed encoder.");return;}
                Directory.CreateDirectory(Videos);
                int w=Screen.width & ~1,h=Screen.height & ~1;
                if(w<2 || h<2 || (long)w*h>16777216) {Notice("Invalid resolution");return;}
                var path=Path.Combine(Videos,"HCam_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff",CultureInfo.InvariantCulture));
                if(postProcessing.Value)window=new PresentedWindow(w,h);
                else pixels=new Texture2D(w,h,TextureFormat.RGB24,false);
                encoder=new VideoWriter(exe,path,w,h,fps.Value,seconds.Value,window!=null);
                nextFrame=0;
                recording=arming=true;
                pending=-1;
                deadline=Time.realtimeSinceStartup+15;
                StartCoroutine(CaptureVideo(encoder));
                Logger.LogInfo("Recording "+path+".mp4");
            }
            catch(Exception e)
            {
                StopVideo();
                Logger.LogWarning("Cannot start recording: "+e.Message);
                Notice("Record failed");
            }
        }

        private IEnumerator CaptureVideo(VideoWriter sink)
        {
            var end=new WaitForEndOfFrame();
            // Never include the GUI pass in which Record was clicked.
            while(recording && encoder==sink && !sink.Ready && !sink.Done)yield return null;
            if(!recording || encoder!=sink || sink.Done)yield break;
            arming=false;
            yield return null;
            if(!recording || encoder!=sink)yield break;
            started=Time.realtimeSinceStartup;
            while(recording && encoder==sink)
            {
                yield return end;
                if(!recording || encoder!=sink)yield break;
                try
                {
                    if(!scene || !scene.flags || scene.flags.isHSceneEnd || sink.Done ||
                        (Screen.width & ~1)!=sink.Width || (Screen.height & ~1)!=sink.Height)
                    {
                        StopVideo();
                        yield break;
                    }
                    float elapsed=Time.realtimeSinceStartup-started;
                    if(elapsed>=sink.Seconds){StopVideo();yield break;}
                    int slot=(int)(elapsed*sink.Fps);
                    if(slot<nextFrame)continue;
                    nextFrame=slot+1;
                    if(!sink.HasRoom) continue;
                    var camera=scene.flags.ctrlCamera;
                    var lens=camera ? camera.thisCmaera : null;
                    var t=lens ? lens.transform : null;
                    var p=t ? t.position : Vector3.zero;
                    var a=t ? t.eulerAngles : Vector3.zero;
                    var action=scene.flags.nowAnimationInfo;
                    string data=string.Format(CultureInfo.InvariantCulture,
                        "{0},{1:F5},{2:F5},{3},{4},{5},{6:F5},{7:F5},{8:F5},{9:F3},{10:F3},{11:F3},{12:F3}",
                        Time.frameCount,elapsed,Time.unscaledDeltaTime,action?.id??-1,
                        Csv(action?.nameAnimation),Csv(scene.flags.nowAnimStateName),p.x,p.y,p.z,a.x,a.y,a.z,lens?lens.fieldOfView:0);
                    sink.Push(slot,window!=null?window.Read():ReadFrame(null),data);
                }
                catch(Exception e){ Logger.LogWarning("Capture stopped: "+e.Message); StopVideo(); }
            }
        }

        private static string Csv(string text) => "\"" + (text??"").Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ") + "\"";

        private byte[] ReadFrame(RenderTexture source)
        {
            var previous=RenderTexture.active;
            try
            {
                RenderTexture.active=source;
                pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0,false);
                return pixels.GetRawTextureData();
            }
            finally {RenderTexture.active=previous;}
        }

        private void StopVideo()
        {
            window?.Dispose();window=null;
            if(pixels)Destroy(pixels);
            pixels=null;
            if(!recording)return;
            recording=false;
            encoder.Finish(nextFrame==0 ? 0 : Time.realtimeSinceStartup-started);
            arming=false;
            deadline=Time.realtimeSinceStartup+25;
        }

        private void PollVideo()
        {
            if(encoder==null)return;
            if(recording && !arming && nextFrame>0 && Time.realtimeSinceStartup-started>=encoder.Seconds) StopVideo();
            if((!recording || arming) && !encoder.Done && Time.realtimeSinceStartup>deadline)
            {
                StopVideo();
                encoder.Kill();
                deadline=float.PositiveInfinity;
            }
            if(!encoder.Done)return;
            StopVideo();
            if(encoder.Error==null)
            {
                Logger.LogInfo("Saved "+encoder.Output+".mp4, frames="+encoder.Frames+", repeated="+encoder.Repeated);
                Notice("Saved / "+encoder.Repeated+" repeats");
            }
            else {Logger.LogWarning("Video export: "+encoder.Error); Notice("Export failed");}
            encoder=null;
        }

        private void OnApplicationQuit()
        {
            StopVideo();
            encoder?.Shutdown();
        }
    }
}

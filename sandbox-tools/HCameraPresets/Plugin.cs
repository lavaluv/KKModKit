using System;
using System.IO;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using LitJson;

namespace KKModKit.HCameraPresets
{
    [BepInPlugin("org.kkmodkit.hcamerapresets", "H Camera Presets", "1.2.0")]
    [BepInProcess("Koikatu.exe")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        [Serializable]
        public sealed class View
        {
            public float[] position, angle, direction;
            public float fov;

            private static float[] Pack(Vector3 v) => new[] { v.x, v.y, v.z };
            private static Vector3 Unpack(float[] v) => new Vector3(v[0],v[1],v[2]);
            private static bool Valid(float[] v) => v!=null && v.Length==3 &&
                Mathf.Abs(v[0])<10000 && Mathf.Abs(v[1])<10000 && Mathf.Abs(v[2])<10000;
            internal bool Usable => Valid(position) && Valid(angle) && Valid(direction) && fov>0 && fov<180;

            internal static View Capture(CameraControl_Ver2 c) => new View {
                position=Pack(c.TargetPos), angle=Pack(c.CameraAngle), direction=Pack(c.CameraDir), fov=c.CameraFov
            };
            internal void Apply(CameraControl_Ver2 c)
            {
                c.TargetPos=Unpack(position);
                // Let CameraUpdate compose the local rotation with the H action base.
                c.Rot=Unpack(angle);
                c.CameraDir=Unpack(direction);
                c.CameraFov=fov;
            }
        }

        [Serializable]
        public sealed class Book { public List<View> cameras; }
        private ConfigEntry<KeyboardShortcut> toggle;
        private readonly ConfigEntry<KeyboardShortcut>[] keys=new ConfigEntry<KeyboardShortcut>[20];
        private HSceneProc scene;
        private Book book;
        private string file;
        private int page, pending=-1;
        private bool folded;
        private const int Rows=5;
        private string status;
        private float until;

        private void Awake()
        {
            if (!System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-ready")) ||
                !System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-tools")))
            {
                enabled = false;
                return;
            }
            file=Path.Combine(Path.Combine(UserData.Path,"HCameraPresets"),"CameraPresets.json");
            ConfigureVideo();
            toggle=Config.Bind("Debug","Toggle",new KeyboardShortcut(KeyCode.K,KeyCode.LeftControl,KeyCode.LeftShift),
                "Toggle the camera panel for this H scene only. Always starts closed.");
            for(int i=0;i<keys.Length;i++)
                keys[i]=Config.Bind("Recall","Camera "+(i+1),KeyboardShortcut.Empty,
                    "Only active while the debug panel is enabled. Avoid the game's number and keypad shortcuts.");
        }

        private CameraControl_Ver2 CameraNow()
        {
            if(!scene || !scene.isActiveAndEnabled || !scene.flags || scene.flags.isHSceneEnd)return null;
            var c=scene.flags.ctrlCamera;
            if(!c || !c.isActiveAndEnabled || !c.thisCmaera || !c.thisCmaera.isActiveAndEnabled)return null;
            var manager=Singleton<Manager.Scene>.Instance;
            if(!manager || manager.IsNowLoadingFade || manager.AddSceneName=="Config" ||
                manager.AddSceneName=="Check" || (scene.sprite && scene.sprite.isFade))return null;
            return c;
        }

        private void Close()
        {
            StopVideo();
            scene=null;book=null;folded=false;pending=-1;page=0;status=null;
        }
        private void OnDisable() => Close();

        private static Book Parse(string json)
        {
            var data=JsonMapper.ToObject<Book>(json);
            if(data==null || data.cameras==null || data.cameras.Exists(x=>x==null || !x.Usable))
                throw new InvalidDataException("Invalid camera data");
            return data;
        }

        private void Toggle()
        {
            if(book!=null){Close();return;}
            scene=FindObjectOfType<HSceneProc>();
            if(!CameraNow()){Close();return;}
            try
            {
                var data=File.Exists(file) ? Parse(File.ReadAllText(file)) :
                    new Book{cameras=new List<View>()};
                book=data;
            }
            catch(Exception e)
            {
                Close();
                Logger.LogWarning("Cannot open "+file+" : "+e.Message);
            }
        }

        private void Update()
        {
            if(book!=null && (!scene || !scene.isActiveAndEnabled || !scene.flags || scene.flags.isHSceneEnd))Close();
            PollVideo();
            if(!Input.anyKeyDown)return;
            if(book!=null && recordKey.Value.IsDown())
            {
                if(recording) StopVideo(); else StartVideo();
                return;
            }
            if(toggle.Value.IsDown()){Toggle();return;}
            if(book==null || !CameraNow())return;
            for(int i=0;i<keys.Length && i<book.cameras.Count;i++)
                if(keys[i].Value.IsDown()){Recall(i);break;}
        }

        private void Notice(string text){status=text;until=Time.unscaledTime+2;}
        private void Recall(int index)
        {
            var c=CameraNow();
            if(book==null || !c || (uint)index>=book.cameras.Count)return;
            book.cameras[index].Apply(c);
            page=index/Rows;pending=-1;
            Notice("Camera "+(index+1));
        }

        private void Edit(int index,bool remove)
        {
            var c=CameraNow();
            if(book==null || !c || (uint)index>book.cameras.Count || (remove && index==book.cameras.Count))return;
            var next=new Book{cameras=new List<View>(book.cameras)};
            if(remove)next.cameras.RemoveAt(index);
            else
            {
                var snapshot=View.Capture(c);
                if(!snapshot.Usable){Notice("Invalid camera");return;}
                if(index==next.cameras.Count)next.cameras.Add(snapshot);
                else next.cameras[index]=snapshot;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var temp=file+".tmp";
                var json=new System.Text.StringBuilder();
                JsonMapper.ToJson(next,new JsonWriter(json){PrettyPrint=true});
                File.WriteAllText(temp,json.ToString());
                if(Parse(File.ReadAllText(temp)).cameras.Count!=next.cameras.Count)
                    throw new InvalidDataException("Incomplete camera list");
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
                book=next;
                page=remove ? Math.Min(page,Math.Max(0,next.cameras.Count-1)/Rows) : index/Rows;
                Notice((remove?"Deleted ":"Saved ")+(index+1));
            }
            catch(Exception e){Logger.LogWarning("Cannot save "+file+" : "+e.Message);Notice("Save failed");}
            pending=-1;
        }

        private void OnGUI()
        {
            if(book==null || !CameraNow())return;
            if(shooting)return;
            if(recording)
            {
                if(arming)GUI.Box(new Rect(Screen.width-190,12,178,28),"Preparing recorder...");
                return;
            }
            int count=book.cameras.Count;
            int pages=Math.Max(1,(count+Rows-1)/Rows);
            int h=folded?34:333;
            var area=new Rect(Screen.width-(folded?100:238),Mathf.Max(8,(Screen.height-h)/2),folded?92:230,h);
            GUI.BeginGroup(area,GUI.skin.box);
            try
            {
                if(folded)
                {
                    if(GUI.Button(new Rect(4,4,84,26),"Cameras"))folded=false;
                    return;
                }
                GUI.Label(new Rect(9,6,145,24),Time.unscaledTime<until && status!=null ? status : "H Camera Presets");
                if(GUI.Button(new Rect(158,4,32,26),"-")){folded=true;pending=-1;return;}
                if(GUI.Button(new Rect(192,4,32,26),"X")){Close();return;}
                for(int i=0;i<Rows;i++)
                {
                    int id=page*Rows+i,y=34+29*i;
                    if(id>=count)break;
                    if(GUI.Button(new Rect(6,y,105,26),"Camera "+(id+1))){Recall(id);return;}
                    if(pending==id)
                    {
                        if(GUI.Button(new Rect(114,y,74,26),"Delete?")){Edit(id,true);return;}
                        if(GUI.Button(new Rect(191,y,33,26),"No"))pending=-1;
                    }
                    else
                    {
                        if(GUI.Button(new Rect(114,y,74,26),"Update")){Edit(id,false);return;}
                        if(GUI.Button(new Rect(191,y,33,26),"X"))pending=id;
                    }
                }
                if(GUI.Button(new Rect(6,180,218,29),"+ Save current view")){Edit(count,false);return;}
                if(page>0 && GUI.Button(new Rect(6,213,55,26),"<")){page--;pending=-1;}
                GUI.Label(new Rect(96,216,65,25),(page+1)+" / "+pages);
                if(page+1<pages && GUI.Button(new Rect(169,213,55,26),">")){page++;pending=-1;}
                if(GUI.Button(new Rect(6,244,145,27),encoder!=null ? "Finishing..." :
                    "Record "+seconds.Value+"s / "+fps.Value+" fps")){StartVideo();return;}
                if(GUI.Button(new Rect(154,244,70,27),"Folder"))OpenVideos();
                if(GUI.Button(new Rect(6,274,218,26),"Screenshot PNG")){StartCoroutine(Screenshot());return;}
                GUI.Label(new Rect(8,303,217,25),"Rec: "+recordKey.Value.ToString().Replace("LeftControl","LCtrl").Replace("LeftShift","LShift"));
            }
            finally { GUI.EndGroup(); }
        }
    }
}

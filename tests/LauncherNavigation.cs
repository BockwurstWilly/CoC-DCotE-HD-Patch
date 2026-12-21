using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Collections;
class UiTest {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
 [STAThread] static void Main(string[] args){
 var a=Assembly.LoadFrom(Path.GetFullPath(args[0]));
 var t=a.GetType("CoCHD.LauncherForm");
 var st=a.GetType("CoCHD.PadState");
 var kind=a.GetType("CoCHD.PadKind");
 using(var f=(Form)Activator.CreateInstance(t,new object[]{Path.GetFullPath(args[1])}))
 using(var b=new Bitmap(1024,576))using(var g=Graphics.FromImage(b)){
 Func<string,object> field=k=>t.GetField(k,Flags).GetValue(f);
 Action<string,object> set=(k,v)=>t.GetField(k,Flags).SetValue(f,v);
 Action draw=()=>t.GetMethod("Render",Flags).Invoke(f,new object[]{g});
 var orig=f.ClientSize;
 Action check=()=>{
 Check(f.ClientSize==orig,"size");int idx=(int)field("focus");
 float off=(float)field("offset");
 Check(idx*47-off>=-0.01 && (idx+1)*47-off<=282.01,"focus "+idx+" / "+off);
 };
 Action<int> pad=key=>{
 var x=Activator.CreateInstance(st);
 if(key>65535)st.GetField("LY").SetValue(x,(short)(key==70000?30000:-30000));
 else st.GetField("Buttons").SetValue(x,(ushort)key);
 t.GetMethod("Navigate",Flags).Invoke(f,new[]{x});
 check();};
 Action<int> tap=key=>{pad(key);pad(0);};
 var scale=(float)field("scale");
 Action<int,int> click=(x,y)=>{draw();t.GetMethod("OnMouseDown",Flags).Invoke(f,new object[]{new MouseEventArgs(MouseButtons.Left,1,(int)(x*scale),(int)(y*scale),0)});};
 Action<int,int> hover=(x,y)=>t.GetMethod("OnMouseMove",Flags).Invoke(f,new object[]{
     new MouseEventArgs(MouseButtons.None,0,(int)(x*scale),(int)(y*scale),0)});
 Action f1=()=>t.GetMethod("ProcessCmdKey",Flags).Invoke(f,new object[]{new Message(),Keys.F1});
 Check(!(bool)field("helpEnabled"),"help off at startup");
 for(int i=0;i<5;i++){
     click(541+i*106,88);
     Check((int)field("cur")==i,"tab "+i);check();
     draw();hover(668,201);
     Check(field("hoveredRow")==null && field("hoveredHint")==null,"silent hover");
 }
 click(548,87);click(935,27);draw();hover(668,291);draw();
 Check((bool)field("helpEnabled") && field("hoveredRow")!=null,"help button");
 if(args.Length>2)b.Save(args[2],System.Drawing.Imaging.ImageFormat.Png);
 tap(2);
 Check(field("hoveredRow")==null && (int)field("focus")==1,"pad takes over help");
 tap(32);hover(668,201);
 Check(!(bool)field("helpEnabled") && field("hoveredRow")==null,"pad help off");
 f1();tap(512);draw();
 Check((bool)field("helpEnabled") && (int)field("cur")==1,"F1 and tab switch");
 f1();
 Check(!(bool)field("helpEnabled"),"F1 off");
 Console.WriteLine("OK quiet startup, opt-in mouse, F1 and pad help");
 click(548,87);var s=field("s");var m=s.GetType().GetField("ModernMouse");
 bool initial=(bool)m.GetValue(s);click(883,197);Check((bool)m.GetValue(s)!=initial,"mouse toggle");
 set("activePadKind",Enum.Parse(kind,"PlayStation"));
 tap(512);tap(4096);Check((bool)m.GetValue(s)==initial,"pad toggle");
 for(int i=0;i<12;i++)tap(2);
 tap(4096);Check((int)field("cur")==6,"open layout");
 for(int i=0;i<22;i++){tap(80000);draw();}
 Check((int)field("focus")==16,"last row");
 tap(70000);Check((int)field("focus")==15,"reverse");
 pad(70000);int held=(int)field("focus");pad(70000);Check((int)field("focus")==held,"repeat delay");
 set("nextRepeat",DateTime.MinValue);pad(70000);Check((int)field("focus")==held-1,"repeat");
 pad(0);tap(8192);Check((int)field("cur")==1,"back");tap(256);
 for(int i=0;i<20;i++){tap(512);draw();tap(256);draw();}
 Check((int)field("cur")==0,"tab switches");
 bool accept=false;Action ask=()=>t.GetMethod("Ask",Flags).Invoke(f,new object[]{"test",new Action(()=>accept=true)});
 ask();draw();tap(4096);Check(!accept,"default no");ask();tap(8);tap(4096);Check(accept,"confirm pad");
 for(int i=0;i<4;i++)tap(512);
 for(int i=0;i<9;i++)tap(2);
 draw();Check((float)field("target")>0,"scroll");
 Console.WriteLine("OK tabs, constant size, mouse, pad, focus, held stick, reverse, layout, confirmation, scrolling");
 }
 }
}

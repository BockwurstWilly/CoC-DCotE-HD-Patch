using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoCHD
{
    sealed partial class LauncherForm
    {
        const int Gold=0xe6c489, Ivory=0xe3e4d6, Rim=0x897449, Dim=0xa7afa0;
        const int ListTop=174, RowHeight=47, VisibleRows=6, ListHeight=VisibleRows*RowHeight;
        Page keysPage, padPage;
        string[] pictures = new string[0];
        int picture;
        Bitmap art;
        float offset, target;
        long tick;
        Action<MouseEventArgs> drag;
        bool keyboard;
        // A hover is transient. Never write it into the navigation index.
        Point? pointer;
        RectangleF hotBounds;

        void UpdateHover(Point location, Hit hit)
        {
            pointer = location;
            RectangleF bounds = hit == null ? RectangleF.Empty : hit.R;
            if (bounds != hotBounds) {
                hotBounds = bounds;
                Invalidate();
            }
            HoverHelp(hit);
        }

        void ClearHover()
        {
            pointer = null;
            if (!hotBounds.IsEmpty) {
                hotBounds = RectangleF.Empty;
                Invalidate();
            }
            HoverHelp(null);
        }

        bool IsHot(RectangleF r)
        {
            return pointer.HasValue && r.Contains(pointer.Value.X / scale, pointer.Value.Y / scale);
        }

        void DrawButtonHover(Graphics g)
        {
            if (!pointer.HasValue || capturing != null) return;
            var hit = HitAt(pointer.Value);
            if (hit == null || hit.HelpRow != null) return;
            var r = hit.R;
            r.Inflate(-1,-1);
            using (var glow = new SolidBrush(Color.FromArgb(32, 255, 183, 68)))
            using (var edge = new Pen(Color.FromArgb(178, 236, 181, 91))) {
                g.FillRectangle(glow,r);
                g.DrawRectangle(edge,r.X,r.Y,r.Width,r.Height);
            }
        }

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);

        static string L(string de,string en) { return T.German?de:en; }
        static RectangleF R(float x,float y,float w,float h){return new RectangleF(x,y,w,h);}
        static Color Ink(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
        float Fit(float sc)
        {
            var a=Screen.FromHandle(Handle).WorkingArea;
            return Math.Min(sc,Math.Min((float)a.Width/W,(float)a.Height/H));
        }

        void LoadPictures()
        {
            try {
                pictures=Directory.GetFiles(Path.Combine(dir,@"MainMenu\ENGAGINGSCREENS"),"*.dds");
                Array.Sort(pictures,StringComparer.OrdinalIgnoreCase);
                if(pictures.Length>0) picture=new Random().Next(pictures.Length);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }

        void ClearArt(){if(art!=null) art.Dispose(); art=null;}
        void StepArt(int step)
        {
            if(pictures.Length<2) return;
            picture=(picture+step+pictures.Length)%pictures.Length;
            ClearArt(); Invalidate();
        }

        static void Box(Graphics g,RectangleF r,int c,int bottom=-1,int edge=-1)
        {
            if(bottom<0) { using(var b=new SolidBrush(Ink(c))) g.FillRectangle(b,r); }
            else using(var b=new LinearGradientBrush(r,Ink(c),Ink(bottom),90f)) g.FillRectangle(b,r);
            if(edge>=0) using(var p=new Pen(Ink(edge))) g.DrawRectangle(p,r.X,r.Y,r.Width,r.Height);
        }
        static void Line(Graphics g,float x,float y,float xx,float yy,int c,float size=1)
        {
            using(var p=new Pen(Ink(c),size)) g.DrawLine(p,x,y,xx,yy);
        }
        static void Caption(Graphics g,string text,RectangleF r,float px,int color=Ivory,bool left=false,string family="Georgia")
        {
            if(string.IsNullOrEmpty(text)) return;
            using(var fmt=new StringFormat {Alignment=left?StringAlignment.Near:StringAlignment.Center,LineAlignment=StringAlignment.Center,
                FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            using(var brush=new SolidBrush(Ink(color)))
            using(var f=new Font(family,px,FontStyle.Regular,GraphicsUnit.Pixel))
            {
                float width=g.MeasureString(text,f,2000,fmt).Width;
                if(width>r.Width) {
                    using(var small=new Font(family,Math.Max(11,px*r.Width/width),FontStyle.Regular,GraphicsUnit.Pixel))
                        g.DrawString(text,small,brush,r,fmt);
                } else g.DrawString(text,f,brush,r,fmt);
            }
        }
        static void Plate(Graphics g,RectangleF r,string text,bool gold=false)
        {
            Box(g,r,0x51472f,0x13130d,gold?0xc0a068:Rim);
            r.Inflate(-3,-3);
            Box(g,r,0x3c3628,0x16160f,0x726142);
            foreach(float x in new[]{r.Left+9,r.Right-9}) {
                float y=r.Top+r.Height/2;
                g.FillEllipse(Brushes.Black,x-3,y-3,6,6);
                Line(g,x-2,y+2,x+2,y-2,Rim,2);
            }
            r.Inflate(-15,0);
            Caption(g,text,r,16,gold?Gold:Ivory);
        }
        void Area(RectangleF r,Action action,string hint=null)
        {
            hits.Add(new Hit{R=r,OnClick=action,Tip=hint});
        }
        void Background(Graphics g)
        {
            int w=(int)Math.Round(W*renderScale),h=(int)Math.Round(H*renderScale);
            if(art==null || art.Width!=w || art.Height!=h)
            {
                ClearArt();
                art=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
                art.SetResolution(96,96);
                using(var b=Graphics.FromImage(art)) {
                    b.ScaleTransform(renderScale,renderScale);
                    b.Clear(Ink(0x040908));
                    b.SmoothingMode=SmoothingMode.AntiAlias;
                    b.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    for(int i=0;i<pictures.Length;i++) {
                        try {
                            using(var bmp=Dds.Load(pictures[picture])) {
                                if(bmp!=null) {
                                    using(var attr=new ImageAttributes()) {
                                        var mat=new ColorMatrix();
                                        mat.Matrix00=1.16f; mat.Matrix11=1.72f; mat.Matrix22=1.72f;
                                        attr.SetColorMatrix(mat);
                                        b.DrawImage(bmp,new Rectangle(6,6,488,564),0,0,bmp.Width,bmp.Height,GraphicsUnit.Pixel,attr);
                                    }
                                    break;
                                }
                            }
                        } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
                        picture=(picture+1)%pictures.Length;
                    }
                    var top=R(5,5,490,250);
                    using(var fade=new LinearGradientBrush(top,Ink(0x020605),Color.FromArgb(0,2,6,5),90f)) {fade.WrapMode=WrapMode.TileFlipXY;b.FillRectangle(fade,top);}
                    var foot=R(5,366,490,205);
                    using(var fade=new LinearGradientBrush(foot,Color.FromArgb(0,1,5,3),Ink(0x010503),90f)) {fade.WrapMode=WrapMode.TileFlipXY;b.FillRectangle(fade,foot);}
                    Caption(b,"C A L L   O F",R(10,36,480,34),22,Gold);
                    Line(b,65,53,156,53,Rim); Line(b,344,53,435,53,Rim);
                    using(var path=new GraphicsPath())
                    using(var font=new FontFamily("Times New Roman"))
                    using(var grad=new LinearGradientBrush(R(0,79,490,68),Ink(0xfff8d7),Ink(0x86a99c),90f)) {
                        path.AddString("CTHULHU",font,0,85,new PointF(0,0),StringFormat.GenericTypographic);
                        var bounds=path.GetBounds();
                        using(var tr=new Matrix(bounds,new[]{new PointF(46,80),new PointF(454,80),new PointF(46,142)})) path.Transform(tr);
                        b.FillPath(grad,path);
                    }
                    Caption(b,"D A R K   C O R N E R S   O F   T H E   E A R T H",R(30,148,440,28),16,0xeee2ca);
                    Box(b,R(494,5,525,565),0x202e27,0x090f0d);
                    Box(b,R(495,6,523,46),0x131b17,0x060b09);
                    using(var pen=new Pen(Ink(Gold),1)) {
                        b.DrawEllipse(pen,510,14,30,30);
                        b.DrawPolygon(pen,new[]{new Point(525,14),new Point(534,41),new Point(511,25),new Point(539,25),new Point(516,41)});
                        b.DrawEllipse(pen,518,26,14,6);
                    }
                    Caption(b,"H D   L A U N C H E R   ·   v"+Version.Text,R(548,7,385,42),14,0xcac9b2,true,"Consolas");
                    Caption(b,"×",R(960,6,50,44),23,Dim);
                    Line(b,493,5,493,571,Rim,4); Line(b,491,5,491,571,Gold);
                    using(var p=new Pen(Ink(Rim))) {b.DrawRectangle(p,1,1,W-2,H-2); b.DrawRectangle(p,6,6,W-12,H-12);}
                }
            }
            var state=g.Save();
            g.ResetTransform();
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.CompositingMode=CompositingMode.SourceCopy;
            g.DrawImage(art,new Rectangle(0,0,w,h),0,0,w,h,GraphicsUnit.Pixel);
            g.Restore(state);
        }

        static void IconMark(Graphics g,int id,float x,int c)
        {
            var state=g.Save();
            g.TranslateTransform(x-12,65);
            using(var p=new Pen(Ink(c),1.6f){LineJoin=LineJoin.Round}) {
                switch(id) {
                    case 0:g.DrawLines(p,new[]{new Point(1,11),new Point(12,2),new Point(23,11)});
                        g.DrawLines(p,new[]{new Point(5,10),new Point(5,21),new Point(10,21),new Point(10,14),new Point(14,14),new Point(14,21),new Point(19,21),new Point(19,10)});break;
                    case 1:g.DrawBezier(p,7,6,1,6,-2,28,7,16);g.DrawBezier(p,17,6,23,6,26,28,17,16);
                        g.DrawLine(p,7,6,17,6);g.DrawLine(p,7,16,17,16);g.DrawLine(p,6,11,10,11);g.DrawLine(p,8,9,8,13);g.DrawLine(p,15,12,16,12);g.DrawLine(p,18,10,19,10);break;
                    case 2:g.DrawRectangle(p,1,3,22,15);g.DrawLine(p,12,18,12,22);g.DrawLine(p,6,22,18,22);
                        g.DrawLines(p,new[]{new Point(4,13),new Point(8,9),new Point(12,13),new Point(16,8),new Point(20,13)});break;
                    case 3:for(int a=0;a<2;a++){g.DrawPolygon(p,new[]{new Point(2,4),new Point(12,6),new Point(12,21),new Point(2,19)});
                        g.DrawLine(p,5,8,9,9);g.DrawLine(p,5,12,9,13);g.TranslateTransform(24,0);g.ScaleTransform(-1,1);} break;
                    default:g.DrawEllipse(p,2,2,20,20);g.DrawLine(p,12,10,12,17);g.DrawLine(p,12,6,12,8);break;
                }
            }
            g.Restore(state);
        }

        int MainTab { get {return cur>4?1:cur;} }
        void Render(Graphics g)
        {
            hits.Clear();
            Background(g);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            Area(R(960,6,50,44),CloseWithSound,T.Get("btn_close"));
            if(pictures.Length>1) for(int j=0;j<2;j++) {
                int d=j==0?-1:1;
                var r=R(j==0?12:442,256,46,90);
                Caption(g,j==0?"‹":"›",r,33,0xa39473);
                Area(r,()=>StepArt(d),L("Wechselt das Bild aus dem Originalmenü.","Switch the picture from the original menu."));
            }
            var play=R(99,445,302,58);
            Box(g,play,0x645033,0x171208,Gold);
            Box(g,R(104,450,292,48),0x554229,0x1b140b,Rim);
            Caption(g,T.German?"S P I E L E N":"P L A Y",play,26,Gold);
            Caption(g,"✧",R(111,446,40,55),24,Gold,false,"Segoe UI Symbol");
            Caption(g,"✧",R(349,446,40,55),24,Gold,false,"Segoe UI Symbol");
            Area(play,PlayNow,L("Strg + Enter · Speichert die Einstellungen und startet das Spiel.","Ctrl + Enter · Save settings and start the game."));
            string status=Warning()??(T.Get("st_found")+"   ·   60 FPS   ·   "+
                (activePadKind==PadKind.None?L("Kein Pad verbunden","No controller"):activePadKind.ToString()));
            if(pendingUpdate!=null || updateBusy)status=updateText+"   ·   Info";
            if(statusMessage!=null)status=statusMessage;
            if(capturing!=null)status=T.Get("keys_capture_hint");
            Caption(g,status,R(15,516,467,32),13,statusMessage==null?Dim:Gold,false,"Segoe UI");
            Area(R(15,516,467,32),()=>SelectPage(4),dir);
            if(activePadKind!=PadKind.None) {
                bool ps=GlyphKind()==PadKind.PlayStation;
                Caption(g,ps?L("L1/R1 Seite · □ Standard · △ Übernehmen · ○ Zurück · Options Spielen","L1/R1 Page · □ Defaults · △ Apply · ○ Back · Options Play"):
                    L("LB/RB Seite · X Standard · Y Übernehmen · B Zurück · Start Spielen","LB/RB Page · X Defaults · Y Apply · B Back · Start Play"),
                    R(12,543,475,23),13,Gold,false,"Segoe UI Symbol");
            }
            int[] edges={495,594,719,819,919,1018};
            for(int j=0;j<5;j++) {
                int index=j;
                bool selected=MainTab==j;
                int col=selected?Gold:Ivory;
                var r=R(edges[j],52,edges[j+1]-edges[j],69);
                Box(g,r,selected?0x554a32:0x20251f,selected?0x1e1e12:0x0c100e,selected?Rim:0x524e3d);
                if(selected)Line(g,r.Left,120,r.Right,120,Gold,2);
                IconMark(g,j,r.X+r.Width/2,col);
                Caption(g,pages[j].Title,R(r.X,91,r.Width,26),16,col);
                Area(r,()=>SelectPage(index),pages[index].Title+" · "+L("Reiter wechseln mit Q und E.","Switch tabs with Q and E."));
            }
            if(cur>4) {
                Caption(g,L("‹ Zurück","‹ Back"),R(506,128,100,38),15,Gold);
                Area(R(504,127,104,40),Back);
            } else {
                Line(g,552,149,640,149,Rim); Line(g,876,149,964,149,Rim);
                Caption(g,"◆",R(631,136,18,26),11,Rim);Caption(g,"◆",R(867,136,18,26),11,Rim);
            }
            var page=pages[cur];
            string title=cur==0?L("Schnellwahl","Quick settings"):cur==3?L("Spiel & Ton","Game & sound"):page.Title;
            Caption(g,title.ToUpperInvariant(),R(625,124,266,48),21,Gold);
            DrawList(g,page);
            if (animTimer.Enabled && pointer.HasValue) UpdateHover(pointer.Value, HitAt(pointer.Value));
            Line(g,527,470,988,470,Rim);
            if(cur==4 && page.Note!=null) {
                if(labsLogo!=null) g.DrawImage(labsLogo,R(18,364,54,54));
                Box(g,R(78,331,405,106),0x142019,0x080e0b,Rim);
                Caption(g,"BockwurstWilly Labs · bockwurstwilly.github.io",R(80,334,400,19),13,Gold);
                Area(R(17,331,467,104),()=>Updater.OpenPage("https://bockwurstwilly.github.io/"));
                int y=355;
                foreach(var line in page.Note().Split('\n')) { Caption(g,line,R(81,y,398,16),11,Dim,false,"Segoe UI"); y+=15; }
                Caption(g,"Made by BockwurstWilly using generative AI",R(81,418,398,16),11,Dim,false,"Segoe UI");
            }
            var reset=R(527,489,212,42);
            var apply=R(776,489,212,42);
            Plate(g,reset,cur==6?L("Zurück","Back"):L("Standard","Defaults"));
            Plate(g,apply,T.Get("btn_apply"),true);
            Area(reset,Defaults,cur==6?L("Zurück zur Steuerung","Back to Controls"):L("F6 · Setzt die aktuelle Seite zurück.","F6 · Reset this page."));
            Area(apply,SaveAndApply,L("F5 · Speichert alle Änderungen.","F5 · Save all changes."));
            Caption(g,"✧",R(739,488,37,43),21,Gold,false,"Segoe UI Symbol");
            if(cur==5 && helpEnabled)Caption(g,L("Entf halten zum Löschen · Esc zum Abbrechen","Hold Del to clear · Esc to cancel"),R(504,536,505,25),13,Dim);
            DrawHelp(g);
            if(question!=null) DrawQuestion(g);
            DrawButtonHover(g);
        }

        void DrawList(Graphics g,Page page)
        {
            var clip=R(516,ListTop,478,ListHeight);
            var state=g.Save();
            g.SetClip(clip);
            if(page.Rows.Count==0 && page.Note!=null)Caption(g,page.Note(),clip,17);
            for(int i=0;i<page.Rows.Count;i++) {
                float y=ListTop+i*RowHeight-offset;
                if(y+RowHeight<=ListTop || y>=clip.Bottom)continue;
                int idx=i;
                var row=page.Rows[i];
                var r=R(525,y,461,RowHeight);
                bool hot = question == null && capturing == null && IsHot(RectangleF.Intersect(clip,r));
                bool selected = focus==i && (capturing!=null ||
                    (hotBounds.IsEmpty && (keyboard || activePadKind!=PadKind.None)));
                if (hot) {
                    using (var glow = new LinearGradientBrush(r, Ink(0x513b20), Ink(0x24271b), 0f))
                        g.FillRectangle(glow,r);
                    Line(g,r.Left,y+1,r.Right,y+1,0x806136);
                }
                if(selected) {
                    Box(g,r,0x3c3b28,0x21261c);
                    Line(g,520,y+2,520,y+RowHeight-2,Gold,3);
                }
                Line(g,r.Left,r.Bottom-1,r.Right,r.Bottom-1,0x454738);
                if(cur==0 && i==2)Line(g,r.Left,r.Bottom-3,r.Right,r.Bottom-3,Rim);
                Caption(g,row.Label,R(529,y,250,RowHeight),17,(hot||selected)?Gold:Ivory,true);
                var v=R(783,y+7,200,33);
                float mid=y+23;
                if(row.Kind==RowKind.Toggle) {
                    Box(g,R(869,mid-14,28,28),0xb29b67,0x594723,0x9b8351);
                    Box(g,R(872,mid-11,22,22),0x020503,0x1f2116,0x161508);
                    if(row.IsOn()) {
                        var pts=new[]{new PointF(871,mid-1),new PointF(880,mid+4),new PointF(905,mid-19),new PointF(882,mid+10),new PointF(879,mid+10)};
                        using(var b=new SolidBrush(Ink(Gold))) g.FillPolygon(b,pts);
                        Line(g,874,mid+1,879,mid+9,0xffedb5);
                    }
                } else if(row.Kind==RowKind.Number) {
                    Line(g,785,mid,918,mid,0x030605,5); Line(g,785,mid+3,918,mid+3,Rim);
                    for(int t=0;t<=10;t++)Line(g,785+t*13,mid-11,785+t*13,mid-6,Rim);
                    float knob=785+133*(float)Math.Max(0,Math.Min(1,row.Ratio()));
                    Box(g,R(knob-7,mid-11,14,22),0xb49b66,0x4c3a21,0x17140c);
                    for(int t=-4;t<6;t+=3)Line(g,knob+t,mid-9,knob+t,mid+9,0x64522f);
                    Caption(g,row.Value(),R(924,y,65,47),14,Gold,false,"Consolas");
                } else if(row.Kind==RowKind.Action) Plate(g,v,row.Value(),true);
                else if(row.Kind==RowKind.Choice) {
                    Box(g,v,0x030605,0x0d110d,Rim);
                    for(int d=-1;d<=1;d+=2) {
                        float x=883+d*84;
                        Box(g,R(x-15,mid-15,30,31),0x463e29,0x211e15,0x615233);
                        using(var b=new SolidBrush(Ink(Gold)))g.FillPolygon(b,new[]{new PointF(x+6*d,mid),
                            new PointF(x-5*d,mid-7),new PointF(x-2*d,mid),new PointF(x-5*d,mid+7)});
                    }
                    Caption(g,row.Value(),R(814,y,138,47),16,Gold);
                } else Caption(g,row.Value(),v,16,Gold);
                hits.Add(new Hit{R=RectangleF.Intersect(clip,r),Hand=row.Kind!=RowKind.Info,HelpRow=row,
                    OnPoint=e=>{
                        focus=idx; Follow(); float x=e.X/scale;
                        if(row.Kind==RowKind.Number && x>=775) BeginDrag(ev=>{
                            row.SetRatio((ev.X/scale-785)/133);Invalidate();},e);
                        else if(row.Kind==RowKind.Choice && x>=v.Left && (x<816 || x>950))ChangeFocused(x<883?-1:1);
                        else ActivateFocused();
                    }});
            }
            g.Restore(state);
            if(MaxOffset>0) {
                float len=ListHeight*(float)VisibleRows/page.Rows.Count;
                float pos=ListTop+(ListHeight-len)*offset/MaxOffset;
                Box(g,R(999,ListTop,7,ListHeight),0x030603,0x070b09,0x494631);
                Box(g,R(998,pos,9,len),0xb99d69,0x564528,Rim);
                hits.Add(new Hit{R=R(990,ListTop,26,ListHeight),OnPoint=e=>{
                    float grab=e.Y/scale-pos;
                    if(grab<0 || grab>len)grab=len/2;
                    animTimer.Stop();
                    BeginDrag(ev=>{
                        offset=target=Math.Max(0,Math.Min(MaxOffset,(ev.Y/scale-ListTop-grab)*MaxOffset/(ListHeight-len)));
                        focus=Math.Max((int)Math.Ceiling(offset/RowHeight),Math.Min(focus,(int)(offset/RowHeight)+VisibleRows-1));
                        Invalidate();
                    },e);
                }});
            }
        }

        int MaxOffset { get {return Math.Max(0,(pages[cur].Rows.Count-VisibleRows)*RowHeight);} }
        void BeginDrag(Action<MouseEventArgs> action,MouseEventArgs e)
        {
            Capture=true;drag=action;action(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e); if(!Capture)drag=null;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);drag=null;Capture=false;
            UpdateHover(e.Location, HitAt(e.Location));
        }
        void Follow()
        {
            keyboard=true;
            // Keep a spare row ahead of navigation. Clamp even during rapid reversals.
            int low=Math.Max(0,(focus-VisibleRows+1)*RowHeight), high=focus*RowHeight;
            offset=Math.Max(low,Math.Min(high,offset));
            target=Math.Min(MaxOffset,Math.Max(0,Math.Max(low+RowHeight,Math.Min(high-RowHeight,target))));
            if(!animTimer.Enabled){tick=Stopwatch.GetTimestamp();animTimer.Start();}
            Invalidate();
        }
        void OnAnimTick(object sender,EventArgs e)
        {
            long now=Stopwatch.GetTimestamp();
            double elapsed=(now-tick)/(double)Stopwatch.Frequency;
            tick=now;
            offset+=(target-offset)*(float)(1-Math.Exp(-elapsed*39));
            if(Math.Abs(offset-target)<0.6f){offset=target;animTimer.Stop();}
            Invalidate();
        }
        void SelectPage(int i)
        {
            if(i<0 || i>=pages.Count || i==cur)return;
            ClearHover();
            CancelCapture(); animTimer.Stop();drag=null;
            cur=i;focus=0;offset=target=0;hits.Clear();
            sounds.Play("page");Invalidate();
        }
        void PageStep(int d){keyboard=true;SelectPage(Math.Max(0,Math.Min(4,MainTab+d)));}
        void Back()
        {
            if(cur>4){int old=cur; SelectPage(1);
                focus=old==6?pages[1].Rows.Count-1:pages[1].Rows.FindIndex(row=>row.Label==T.Get("keys_title"));
                Follow();
            }else CloseWithSound();
        }

        void Defaults()
        {
            if(cur==6){Back();return;}
            var def=new PatchSettings();
            if(cur==0 || cur==1){s.ModernMouse=def.ModernMouse;s.Pad=def.Pad;}
            if(cur==0 || cur==2)s.FilmGrain=def.FilmGrain;
            if(cur==0 || cur==3){s.Language=L("Deutsch","English");s.Subtitles=def.Subtitles;s.SkipIntro=def.SkipIntro;}
            if(cur==1){
                s.Sens=def.Sens;s.PadLook=def.PadLook;s.PadInvert=false;s.Glyphs="auto";
                if(options.Loaded)options.InvertMouse=false;
            }
            if(cur==2){
                s.Mode=def.Mode;s.Resolution=def.Resolution;s.Msaa=def.Msaa;
                s.Anisotropy=def.Anisotropy;s.VSync=def.VSync;s.StretchFullscreenImages=def.StretchFullscreenImages;
            }
            if(cur==4){s.Sounds=sounds.Enabled=def.Sounds;s.UpdateCheck=def.UpdateCheck;}
            if(cur==5 && options.Loaded) {
                Ask(L("Originalbelegung wiederherstellen?","Restore original bindings?"),()=>{options.Apply(GameOptions.OriginalLayout());Invalidate();});
                return;
            }
            ShowStatus(L("Standardwerte · ","Defaults · ")+pages[cur].Title);
        }

        string question;
        Action accepted;
        bool yes;
        void Ask(string message,Action action)
        {
            ClearHover();
            question=message;accepted=action;yes=false;hits.Clear();Invalidate();
        }
        void Answer(bool ok)
        {
            ClearHover();
            var action=accepted;question=null;accepted=null;hits.Clear();Invalidate();
            if(ok && action!=null)action();
        }
        void DrawQuestion(Graphics g)
        {
            hits.Clear();
            using(var cover=new SolidBrush(Color.FromArgb(180,0,0,0)))g.FillRectangle(cover,0,0,W,H);
            Box(g,R(215,194,594,190),0x212f28,0x0c1311,Rim);
            int y=215;
            foreach(string line in question.Split('\n')){Caption(g,line,R(230,y,564,35),17);y+=35;}
            for(int i=0;i<2;i++){
                bool ok=i==1;
                var r=R(298+i*232,308,196,44);
                Plate(g,r,ok?L("Ja","Yes"):L("Nein","No"),yes==ok);
                if(yes==ok)Line(g,r.Left,357,r.Right,357,Gold,2);
                Area(r,()=>Answer(ok));
            }
        }

        public string Bench(float sc,bool cached)
        {
            renderScale=sc;cur=6;snapshotMode=true;focus=0;
            var samples=new List<double>();
            using(var b=new Bitmap((int)(W*sc),(int)(H*sc),PixelFormat.Format32bppPArgb)){
                b.SetResolution(96,96);
                using(var g=Graphics.FromImage(b)){
                    g.ScaleTransform(sc,sc);
                    for(int i=0;i<61;i++){
                        if(!cached)ClearArt();
                        offset=MaxOffset*i/60f;
                        focus=(int)(offset/RowHeight)+2;
                        var sw=Stopwatch.StartNew(); Render(g);sw.Stop();
                        if(i>0)samples.Add(sw.Elapsed.TotalMilliseconds);
                    }
                }
            }
            samples.Sort();
            return string.Format(Inv,"Scroll {0:P0} cached={1} median={2:F2}ms p95={3:F2}ms",sc,cached,samples[30],samples[56]);
        }
    }
}

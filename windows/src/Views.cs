using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VoiceDive
{
    internal static class UI
    {
        internal static readonly Color Navy = Color.FromArgb(12,34,59), Ink = Color.FromArgb(18,44,70),
            Gray = Color.FromArgb(71,96,120), Light = Color.FromArgb(240,245,250), Blue = Color.FromArgb(0,97,181),
            Pale = Color.FromArgb(222,237,252), Mint = Color.FromArgb(85,231,201);
        internal static Font Font(int size,bool bold=false)
        {
            return new Font("Microsoft JhengHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal static T Add<T>(Control parent,T c,int x,int y,int w,int h) where T:Control
        {
            c.SetBounds(x,y,w,h); parent.Controls.Add(c); return c;
        }
        internal static Label Text(Control parent,string caption,int x,int y,int w,int h,int size=15,bool bold=false,Color? color=null)
        {
            return Add(parent,new Label { Text=caption,ForeColor=color ?? Ink, BackColor=Color.Transparent,
                Font=Font(size,bold),TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true },x,y,w,h);
        }
        internal static Button Button(Control parent,string caption,int x,int y,int w,int h,Action click,bool primary=false)
        {
            var b = Add(parent,new Button { Text=caption,Font=Font(15,true),Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
                BackColor=primary ? Blue : Pale,ForeColor=primary ? Color.White : Blue,UseVisualStyleBackColor=false },x,y,w,h);
            b.FlatAppearance.BorderSize=0;
            b.Click += delegate { click(); };
            return b;
        }
        internal static TextBox Field(Control parent,string name,int x,int y,int w,int h,bool multi=false)
        {
            return Add(parent,new TextBox { AccessibleName=name,Font=Font(16),BackColor=Color.White,ForeColor=Ink,
                Multiline=multi,BorderStyle=BorderStyle.FixedSingle,ScrollBars=multi ? ScrollBars.Vertical : ScrollBars.None },x,y,w,h);
        }
        internal static CheckBox Check(Control p,string name,int x,int y,int w)
        {
            return Add(p,new CheckBox { Text=name,Font=Font(15),ForeColor=Ink,BackColor=Color.Transparent },x,y,w,30);
        }
        internal static ComboBox Combo(Control p,string name,int x,int y,int w)
        {
            return Add(p,new ComboBox { AccessibleName=name,Font=Font(15),DropDownStyle=ComboBoxStyle.DropDownList },x,y,w,32);
        }
        internal static Panel Card(Control parent,int y,int h)
        {
            return Add(parent,new Panel { BackColor=Color.White },24,y,672,h);
        }
    }

    internal sealed class Wave : Control
    {
        internal bool Listening;
        internal double Phase;
        internal int Level;
        internal Wave() { DoubleBuffered=true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=Width/130f;
            g.ScaleTransform(scale,Height/96f);
            using (var pen = new Pen(Listening ? UI.Mint : Color.FromArgb(116,201,255),6))
            {
                pen.StartCap=pen.EndCap=LineCap.Round;
                for (int i=0;i<13;i++)
                {
                    float amount=(float)(5+Math.Pow(Math.Sin(i*Math.PI/12),1.5)*(Listening ?
                        3+Math.Min(31,Level*0.55)*(0.55+0.45*Math.Sin(i*1.7+Phase)) : 8+20*Math.Abs(Math.Cos(i*1.05))));
                    g.DrawLine(pen,5+10*i,48-amount,5+10*i,48+amount);
                }
            }
        }
    }

    internal sealed class Overlay : Form
    {
        readonly Label headline, detail;
        readonly Panel stripe;
        readonly PictureBox picture;
        internal Overlay()
        {
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.None; TopMost=true; ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            ClientSize=new Size(490,90); BackColor=UI.Navy;
            stripe=UI.Add(this,new Panel { BackColor=UI.Mint },0,0,5,90);
            headline=UI.Text(this,"VoiceDive",19,8,453,28,16,true,UI.Mint);
            detail=UI.Text(this,"",19,36,453,46,15,false,Color.White);
            picture=UI.Add(this,new PictureBox { Visible=false,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(5,21,36) },0,0,1,1);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp=base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }
        }
        internal void ClearImage()
        {
            var old=picture.Image; picture.Image=null; picture.Visible=false;
            if (old!=null) old.Dispose();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible && picture!=null) ClearImage();
            base.OnVisibleChanged(e);
        }
        internal void Present(string title,string message,bool approval=false,Bitmap image=null)
        {
            ClearImage();
            var area=Screen.FromHandle(Native.GetForegroundWindow()).WorkingArea;
            float scale=1;
            using (var g=CreateGraphics()) scale=g.DpiX/96f;
            int width=Math.Min(area.Width-36,(int)((image!=null ? 830 : approval && message.Length>58 ? 850 : 510)*scale));
            int pad=(int)(18*scale);
            int room=width-2*pad;
            int body=TextRenderer.MeasureText(message,detail.Font,new Size(room-10,0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height+12;
            if (approval && (body>area.Height-130*scale ||
                TextRenderer.MeasureText(title,headline.Font).Width>room))
                throw new InvalidOperationException("畫面無法完整顯示確認內容，請分段輸入。");
            int height=Math.Max((int)(92*scale),Math.Min(body+(int)(54*scale),approval ? area.Height-60 : (int)(186*scale)));
            int previewHeight=0;
            if (image!=null)
            {
                previewHeight=Math.Min((int)(420*scale),Math.Min(area.Height-height-76,
                    Math.Max((int)(148*scale),(int)(room*(double)image.Height/image.Width))));
                if (previewHeight<110) throw new InvalidOperationException("視窗預覽空間不足，請調整顯示比例。");
                picture.Image=new Bitmap(image);
                picture.SetBounds(pad,height-3,room,previewHeight);
                picture.Visible=true;
            }
            ClientSize=new Size(width,height+previewHeight+(image==null ? 0 : pad));
            stripe.Height=ClientSize.Height;
            headline.SetBounds(pad,(int)(7*scale),room,(int)(29*scale));
            detail.SetBounds(pad,(int)(36*scale),room,height-(int)(44*scale));
            headline.Text=title; detail.Text=message;
            Location=new Point(area.Left+(area.Width-Width)/2,area.Bottom-Height-24);
            if (!Visible) Show();
        }
    }
}

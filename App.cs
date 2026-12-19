using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Drawing.Text;
using System.Text.RegularExpressions;

namespace GameClips {
 static class Program {
  [STAThread] static void Main(){
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);UiFont.Load();
   bool fresh;using(var mutex=new Mutex(true,"Local\\ComprClip",out fresh)){
    if(!fresh){MessageBox.Show("Этот экземпляр программы уже запущен.");return;}
    try{Application.Run(new MainForm());}catch(Exception e){Core.Log(e.ToString());MessageBox.Show(e.ToString(),"Ошибка ComprClip",MessageBoxButtons.OK,MessageBoxIcon.Error);}
   }
  }
 }
 // Inter is distributed under the SIL OFL in fonts/OFL.txt.
 static class UiFont {
  static PrivateFontCollection fonts=new PrivateFontCollection();
  static FontFamily family;
  [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern int AddFontResourceEx(string filename,uint flags,IntPtr reserved);
  public static void Load(){
   try{
    foreach(string name in new[]{"Inter_400Regular.ttf","Inter_700Bold.ttf"}){
     string path=Path.Combine(Core.Home,"fonts",name);
     if(!File.Exists(path))return;
     AddFontResourceEx(path,0x10,IntPtr.Zero); // FR_PRIVATE; no global installation
     fonts.AddFontFile(path);
    }
    family=fonts.Families.FirstOrDefault(x=>x.Name=="Inter");
   }catch(Exception e){Core.Log("Шрифт: "+e.Message);}
  }
  public static Font Make(float size,bool bold=false){
   try{if(family!=null)return new Font(family,size,bold?FontStyle.Bold:FontStyle.Regular);}catch{}
   return new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular);
  }
 }
 static class UiTheme {
  public static readonly Color Bg=Color.FromArgb(15,18,29),Surface=Color.FromArgb(24,29,44),Text=Color.FromArgb(239,237,247),Muted=Color.FromArgb(169,165,184),Accent=Color.FromArgb(111,93,214);
  public static void FormStyle(Form f){f.BackColor=Bg;f.ForeColor=Text;f.Font=UiFont.Make(10);}
  public static void ButtonStyle(Button b){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.BackColor=Color.FromArgb(48,44,61);b.ForeColor=Text;b.Font=UiFont.Make(9.5f);}
 }
 public class SlimProgress:Control {
  int value,target;
  System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer{Interval=16};
  protected override void Dispose(bool disposing){if(disposing)motion.Dispose();base.Dispose(disposing);}
  public int Value{get{return value;}set{target=Math.Max(0,Math.Min(100,value));if(target<=this.value){this.value=target;Invalidate();}else motion.Start();}}
  public SlimProgress(){motion.Tick+=(s,e)=>{value=Math.Min(target,value+Math.Max(1,(target-value)/4));Invalidate();if(value==target)motion.Stop();};SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);Height=7;}
  protected override void OnPaint(PaintEventArgs e){
   e.Graphics.Clear(BackColor);
   using(var track=new SolidBrush(Color.FromArgb(52,47,65)))e.Graphics.FillRectangle(track,0,0,Width,Height);
   if(value>0)using(var fill=new SolidBrush(UiTheme.Accent))e.Graphics.FillRectangle(fill,0,0,(int)Math.Round(Width*value/100.0),Height);
  }
 }
 public class SoftButton:Button {
  bool hover;
  public int NavIcon{get;set;}
  int glow;
  System.Windows.Forms.Timer fade=new System.Windows.Forms.Timer{Interval=16};
  protected override void Dispose(bool disposing){if(disposing)fade.Dispose();base.Dispose(disposing);}
  public SoftButton(){fade.Tick+=(s,e)=>{glow=Math.Max(0,Math.Min(8,glow+(hover?1:-1)));Invalidate();if(glow==0||glow==8)fade.Stop();};NavIcon=-1;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;fade.Start();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;fade.Start();}
  protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
  protected override void OnPaint(PaintEventArgs e){
   if(Width<3||Height<3)return;var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.Clear(Parent==null?UiTheme.Bg:Parent.BackColor);
   var r=new Rectangle(0,0,Width-1,Height-1);int d=Math.Max(2,Math.Min(14,Math.Min(r.Width,r.Height)));
   using(var path=new System.Drawing.Drawing2D.GraphicsPath()){
    path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();
    Color c=Enabled?(glow>0?ControlPaint.Light(BackColor,glow*.022f):BackColor):Color.FromArgb(38,35,44);
    using(var brush=new SolidBrush(c))g.FillPath(brush,path);if(Focused)using(var pen=new Pen(Color.FromArgb(170,158,240)))g.DrawPath(pen,path);
   }
   Color ink=Enabled?ForeColor:Color.FromArgb(133,128,148);
   int left=NavIcon>=0?40:10;
   if(NavIcon>=0)DrawNavIcon(g,ink,13,(Height-18)/2);
   var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|(TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter);
   TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Math.Max(1,Width-left-10),Height),ink,flags);
  }
  void DrawNavIcon(Graphics g,Color ink,int x,int y){
   using(var pen=new Pen(ink,1.5f)){
    pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
    if(NavIcon==0){for(int i=0;i<3;i++){g.DrawRectangle(pen,x,y+2+i*6,2,2);g.DrawLine(pen,x+6,y+3+i*6,x+17,y+3+i*6);}}
    else if(NavIcon==1){g.DrawPolygon(pen,new[]{new Point(x,y+3),new Point(x+7,y+3),new Point(x+9,y+6),new Point(x+18,y+6),new Point(x+18,y+16),new Point(x,y+16)});}
    else if(NavIcon==2){g.DrawEllipse(pen,x+3,y+3,12,12);g.DrawEllipse(pen,x+6,y+6,6,6);for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(pen,x+9+(float)(6*Math.Cos(a)),y+9+(float)(6*Math.Sin(a)),x+9+(float)(8*Math.Cos(a)),y+9+(float)(8*Math.Sin(a)));}}
    else{g.DrawRectangle(pen,x+2,y,14,18);for(int i=0;i<3;i++)g.DrawLine(pen,x+5,y+5+i*4,x+13,y+5+i*4);}
   }
  }
 }
 public partial class MainForm:Form {
  QueueData q; ListBox roots; DataGridView grid; ComboBox codec,preset; NumericUpDown cq,min;
  Label status,toolsLabel,percentLabel; Label[] statValues; SlimProgress progress; TableLayoutPanel shell,progressArea; Panel progressTrack; ToolTip statusTip; bool compressionActive; Button start,stop,scan,test,replace,retry,compare,add,remove,forget,openLog,apply,checkNvenc;
  CancellationTokenSource cancel; bool busy; DateTime lastProgress=DateTime.MinValue;
  static readonly Color Bg=UiTheme.Bg,PanelColor=UiTheme.Surface,Fg=UiTheme.Text,Muted=UiTheme.Muted,Accent=UiTheme.Accent;
  static string SizeText(long n){if(n<0)return "-";string[] u={"Б","КБ","МБ","ГБ","ТБ"};double v=n;int i=0;while(v>=1024&&i<4){i++;v/=1024;}return v.ToString(i==0?"F0":"F1")+" "+u[i];}
  static Label L(string s,int size=10,bool bold=false){return new Label{Text=s,AutoSize=true,ForeColor=Fg,Font=UiFont.Make(size,bold),Margin=new Padding(5,7,5,4)};}
  Button B(string s,EventHandler click,bool primary=false){var b=new SoftButton{Text=s,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlatStyle=FlatStyle.Flat,BackColor=primary?Accent:Color.FromArgb(39,46,66),ForeColor=Fg,Padding=new Padding(12,7,12,7),Margin=new Padding(4),MinimumSize=new Size(0,36),Font=UiFont.Make(9.5f)};b.FlatAppearance.BorderSize=0;b.Click+=click;return b;}
  FlowLayoutPanel Flow(){return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,BackColor=Bg,Padding=new Padding(4)};}
  void DarkInput(Control c){c.BackColor=Color.FromArgb(39,46,66);c.ForeColor=Fg;var cb=c as ComboBox;if(cb!=null){cb.FlatStyle=FlatStyle.Flat;cb.DrawMode=DrawMode.OwnerDrawFixed;cb.DrawItem+=(s,e)=>{if(e.Index<0)return;using(var brush=new SolidBrush((e.State&DrawItemState.Selected)!=0?Color.FromArgb(64,55,96):cb.BackColor))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,cb.Items[e.Index].ToString(),cb.Font,e.Bounds,Fg,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);};} }
  Panel Card(){return new Panel{Dock=DockStyle.Fill,BackColor=PanelColor,Padding=new Padding(12),Margin=new Padding(0,6,0,6)};}
  Panel pages; Button[] nav; Panel[] views;
  void ShowPage(int i){for(int n=0;n<views.Length;n++){views[n].Visible=n==i;nav[n].BackColor=n==i?Color.FromArgb(56,48,101):PanelColor;nav[n].Invalidate();}views[i].BringToFront();}
  void Info(string t){MessageBox.Show(this,t,"ComprClip",MessageBoxButtons.OK,MessageBoxIcon.Information);}
  void Error(string t){MessageBox.Show(this,t,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error);}
  public MainForm(){
   Text="ComprClip 0.4.0";Size=new Size(1330,820);MinimumSize=new Size(1100,720);StartPosition=FormStartPosition.CenterScreen;BackColor=Bg;ForeColor=Fg;Font=UiFont.Make(10);AutoScaleMode=AutoScaleMode.Dpi;
   q=Core.Load();
   if(q==null||q.Jobs==null||q.Roots==null)throw new IOException("Очередь повреждена. Восстановите queue.json из queue.json.bak при закрытой программе.");
   foreach(var j in q.Jobs){
    if(j.State=="Обработка"){
     string p=Core.OutputName(j)+".partial.mp4";
     // This path is unique to an application-owned job. Never delete originals.
     try{if(File.Exists(p))File.Delete(p);}catch(Exception e){Core.Log(e.Message);}
     j.State="Ожидает";j.Note="Возобновление после прерывания";
    }else if(j.State=="Замена"){j.State="Проверить замену";j.Note="Прерывание замены. Проверьте резервную копию: "+j.Backup+" и цель: "+j.Target;}
   }
   shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,BackColor=Bg,Padding=new Padding(0)};shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,225));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,42));Controls.Add(shell);
   var sidebar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,BackColor=PanelColor,Padding=new Padding(14)};shell.Controls.Add(sidebar,0,0);shell.SetRowSpan(sidebar,2);
   Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
   sidebar.Controls.Add(new PictureBox{Width=50,Height=50,Image=new Icon(Path.Combine(Core.Home,"ComprClip.ico"),48,48).ToBitmap(),Margin=new Padding(8,12,0,0)});
   var brand=L("ComprClip",19,true);brand.Margin=new Padding(6,16,6,0);sidebar.Controls.Add(brand);
   var sub=L("0.4.0   /   NVENC",9);sub.ForeColor=Muted;sub.Margin=new Padding(8,0,6,28);sidebar.Controls.Add(sub);
   pages=new Panel{Dock=DockStyle.Fill,Padding=new Padding(5)};shell.Controls.Add(pages,1,0);views=new Panel[3];nav=new Button[3];string[] names={"Очередь", "Папки", "Настройки"};for(int i=0;i<3;i++){int index=i;nav[i]=B(names[i],(x,y)=>ShowPage(index));((SoftButton)nav[i]).NavIcon=i;nav[i].AutoSize=false;nav[i].Size=new Size(187,46);nav[i].TextAlign=ContentAlignment.MiddleLeft;sidebar.Controls.Add(nav[i]);views[i]=new Panel{Dock=DockStyle.Fill,BackColor=Bg,Padding=new Padding(18)};pages.Controls.Add(views[i]);}
   var header=Flow();header.Controls.Add(L("Проверка кодировщика",14,true));toolsLabel=L("",9);toolsLabel.Margin=new Padding(8,12,4,0);header.Controls.Add(toolsLabel);
   checkNvenc=B("Проверить NVENC",(s,e)=>CheckNvenc(),true);header.Controls.Add(checkNvenc);
   header.Controls.Add(B("Драйвер NVIDIA",(s,e)=>OpenLink(NvencHelp.DriverUrl)));header.Controls.Add(B("FFmpeg 8.0.1",(s,e)=>OpenLink(NvencHelp.FFmpegUrl)));
   var folderArea=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Padding=new Padding(4),BackColor=PanelColor};folderArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));folderArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,170));folderArea.RowStyles.Add(new RowStyle(SizeType.Absolute,38));folderArea.RowStyles.Add(new RowStyle(SizeType.Percent,100));
   folderArea.Controls.Add(L("Папки",11,true),0,0);roots=new ListBox{Dock=DockStyle.Fill,BackColor=PanelColor,ForeColor=Fg,BorderStyle=BorderStyle.FixedSingle,SelectionMode=SelectionMode.MultiExtended};folderArea.Controls.Add(roots,0,1);
   var folderButtons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};add=B("+ Добавить",(s,e)=>AddFolder());remove=B("Убрать",(s,e)=>RemoveFolder());folderButtons.Controls.Add(add);folderButtons.Controls.Add(remove);folderArea.Controls.Add(folderButtons,1,1);
   var cfg=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,BackColor=PanelColor,Padding=new Padding(10)};
   cfg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));cfg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));cfg.RowStyles.Add(new RowStyle(SizeType.Percent,50));cfg.RowStyles.Add(new RowStyle(SizeType.Percent,50));
   codec=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};codec.Items.AddRange(new object[]{"HEVC","AV1 — эксперимент"});codec.SelectedIndex=0;
   cq=new NumericUpDown{Minimum=1,Maximum=35,Value=22,TextAlign=HorizontalAlignment.Left};
   preset=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};preset.Items.AddRange(new object[]{"p1","p2","p3","p4","p5","p6","p7"});preset.SelectedIndex=6;
   min=new NumericUpDown{Minimum=15,Maximum=95,Value=15};
   cfg.Controls.Add(Field("Кодек",codec),0,0);cfg.Controls.Add(Field("Качество CQ",cq),1,0);cfg.Controls.Add(Field("Пресет NVENC",preset),0,1);cfg.Controls.Add(Field("Минимальная экономия (%)",min),1,1);
   scan=B("Добавить в очередь",(s,e)=>{Scan();ShowPage(0);},true);apply=B("Применить к выбранным",(s,e)=>ApplySettings());test=B("Тест CQ 18 / 19 / 20 / 22",(s,e)=>AddTests());
   var actions=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,AutoSize=true,Margin=new Padding(0,0,0,8)};actions.RowStyles.Add(new RowStyle(SizeType.AutoSize));actions.RowStyles.Add(new RowStyle(SizeType.AutoSize));start=B("Сжать",(s,e)=>Start(),true);stop=B("Стоп",(s,e)=>{if(cancel!=null)cancel.Cancel();});retry=B("Повторить",(s,e)=>Retry());forget=B("Убрать из очереди",(s,e)=>Forget());compare=B("Сравнить",(s,e)=>Compare());replace=B("Освободить место…",(s,e)=>Replace());openLog=B("Журнал",(s,e)=>{var p=Path.Combine(Core.Data,"compressor.log");if(File.Exists(p))Process.Start(p);else Info("Журнал ещё пуст.");});
   var runBar=Flow();var editBar=Flow();runBar.Padding=editBar.Padding=new Padding(0);
   runBar.Controls.Add(B("+ Папки",(s,e)=>ShowPage(1)));foreach(Button b in new[]{start,stop,compare,replace})runBar.Controls.Add(b);
   var menu=new ContextMenuStrip();
   Button[] extraButtons={test,apply,retry,forget};
   Action[] extraActions={AddTests,ApplySettings,Retry,Forget};
   for(int i=0;i<extraButtons.Length;i++){
    var button=extraButtons[i];var callback=extraActions[i];
    var item=menu.Items.Add(button.Text);
    item.Click+=(x,y)=>{if(button.Enabled)callback();};
    menu.Opening+=(x,y)=>item.Enabled=button.Enabled;
   }
   runBar.Controls.Add(B("Ещё…",(x,y)=>{var b=(Button)x;menu.Show(b,0,b.Height);}));
   editBar.Visible=false;
   replace.BackColor=Color.FromArgb(85,48,60);
   actions.Controls.Add(runBar,0,0);actions.Controls.Add(editBar,0,1);
   grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,ScrollBars=ScrollBars.Both,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=true,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,RowHeadersVisible=false,BackgroundColor=PanelColor,BorderStyle=BorderStyle.None,EnableHeadersVisualStyles=false,GridColor=Color.FromArgb(39,46,66)};
   grid.ContextMenuStrip=menu;
   grid.CellMouseDown+=(x,y)=>{if(y.Button==MouseButtons.Right&&y.RowIndex>=0&&!grid.Rows[y.RowIndex].Selected){grid.ClearSelection();grid.Rows[y.RowIndex].Selected=true;}};
   grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(39,46,66);grid.ColumnHeadersDefaultCellStyle.ForeColor=Fg;grid.ColumnHeadersHeight=40;grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;grid.DefaultCellStyle.BackColor=PanelColor;grid.DefaultCellStyle.ForeColor=Fg;grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(64,55,96);grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(28,34,51);grid.RowTemplate.Height=40;grid.DefaultCellStyle.Font=UiFont.Make(9.5f);grid.DefaultCellStyle.Padding=new Padding(8,0,6,0);grid.DefaultCellStyle.WrapMode=DataGridViewTriState.False;grid.ColumnHeadersDefaultCellStyle.Font=UiFont.Make(9,true);grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(8,0,4,0);grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;grid.CellPainting+=(sender,args)=>{if(args.RowIndex==-1&&args.ColumnIndex>=0){args.Paint(args.ClipBounds,DataGridViewPaintParts.All);using(var pen=new Pen(Color.FromArgb(71,65,84)))args.Graphics.DrawLine(pen,args.CellBounds.Right-1,args.CellBounds.Top+9,args.CellBounds.Right-1,args.CellBounds.Bottom-9);args.Handled=true;}};grid.DefaultCellStyle.SelectionForeColor=Fg;
   Col("Клип",242);Col("Кодек / CQ",125);Col("До",84);Col("После",84);Col("Экономия",99);Col("Состояние",135);Col("Детали",220);LoadColumnWidths();grid.SelectionChanged+=(s,e)=>Buttons();grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&!busy)Compare();};
   var bottom=BuildStats();
   progressArea=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0),Padding=new Padding(22,0,22,6),BackColor=Bg};
   progressArea.RowStyles.Add(new RowStyle(SizeType.Absolute,32));progressArea.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
   status=new Label{Text="Готов к работе",ForeColor=Muted,Font=UiFont.Make(9),Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0)};
   statusTip=new ToolTip();status.TextChanged+=(x,y)=>statusTip.SetToolTip(status,status.Text);
   progressTrack=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0),BackColor=Bg};
   percentLabel=new Label{Dock=DockStyle.Right,Width=66,Text="0%",TextAlign=ContentAlignment.MiddleRight,ForeColor=Accent,Font=UiFont.Make(9,true)};
   var meterHost=new Panel{Dock=DockStyle.Fill,Padding=new Padding(0,10,9,10),BackColor=Bg};
   progress=new SlimProgress{Dock=DockStyle.Fill,BackColor=Bg};meterHost.Controls.Add(progress);progressTrack.Controls.Add(meterHost);progressTrack.Controls.Add(percentLabel);
   progressArea.Controls.Add(status,0,0);progressArea.Controls.Add(progressTrack,0,1);progressTrack.Visible=false;
   foreach(Control c in new Control[]{codec,preset,cq,min})DarkInput(c);
   var queueLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};queueLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));queueLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));queueLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));queueLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,88));views[0].Controls.Add(queueLayout);queueLayout.Controls.Add(L("Очередь",22,true),0,0);queueLayout.Controls.Add(actions,0,1);queueLayout.Controls.Add(grid,0,2);queueLayout.Controls.Add(bottom,0,3);
   var foldersLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};foldersLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));foldersLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));foldersLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));foldersLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,65));views[1].Controls.Add(foldersLayout);foldersLayout.Controls.Add(L("Папки",22,true),0,0);foldersLayout.Controls.Add(L("Добавьте папки с клипами на любых дисках."),0,1);foldersLayout.Controls.Add(folderArea,0,2);var scanBar=Flow();scanBar.Controls.Add(scan);foldersLayout.Controls.Add(scanBar,0,3);
   var settingsLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,AutoScroll=true,AutoScrollMinSize=new Size(0,630)};settingsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));settingsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));settingsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,205));settingsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,150));settingsLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));views[2].Controls.Add(settingsLayout);settingsLayout.Controls.Add(L("Настройки сжатия",22,true),0,0);settingsLayout.Controls.Add(L("Параметры новых заданий. Для существующих — примените к выбранным."),0,1);var settingsCard=Card();settingsCard.Controls.Add(cfg);cfg.BackColor=PanelColor;settingsLayout.Controls.Add(settingsCard,0,2);settingsLayout.Controls.Add(header,0,3);InstallSettings(settingsLayout,header);((SoftButton)openLog).NavIcon=3;openLog.TextAlign=ContentAlignment.MiddleLeft;openLog.AutoSize=false;openLog.Size=new Size(187,44);shell.Controls.Add(progressArea,1,1);SetCompression(false);ShowPage(0);
   FormClosing+=(s,e)=>{if(busy){e.Cancel=true;if(MessageBox.Show(this,"Остановить обработку? После завершения текущей операции закройте окно повторно.","Обработка",MessageBoxButtons.YesNo)==DialogResult.Yes)cancel.Cancel();}else {SaveColumnWidths();Save();}};
   RefreshRoots();RefreshRows();CheckTools();Save();
  }
  Panel Field(string title,Control input){
   var p=new Panel{Dock=DockStyle.Fill,Padding=new Padding(8,2,8,6),Margin=new Padding(4)};
   var label=new Label{Text=title,Dock=DockStyle.Top,Height=27,ForeColor=Muted,Font=UiFont.Make(9)};
   input.Dock=DockStyle.Top;input.Font=UiFont.Make(11);p.Controls.Add(input);p.Controls.Add(label);return p;
  }
  TableLayoutPanel BuildStats(){
   var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Margin=new Padding(0,8,0,0)};
   string[] captions={"В очереди","Ожидают","К освобождению","Освобождено","Ошибки"};statValues=new Label[captions.Length];
   for(int i=0;i<captions.Length;i++){
    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
    var card=new Panel{Dock=DockStyle.Fill,BackColor=PanelColor,Padding=new Padding(12,9,6,6),Margin=new Padding(i==0?0:4,0,i==4?0:4,0)};
    var cap=new Label{Text=captions[i],Dock=DockStyle.Top,Height=22,ForeColor=Muted,Font=UiFont.Make(9),AutoEllipsis=true};
    var value=new Label{Text="0",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=UiFont.Make(15,true),ForeColor=i==2||i==3?Color.FromArgb(126,215,179):Fg,AutoEllipsis=true};
    card.Controls.Add(value);card.Controls.Add(cap);statValues[i]=value;row.Controls.Add(card,i,0);
   }return row;
  }
  void Col(string s,int w){
   var c=new DataGridViewTextBoxColumn{HeaderText=s,Width=w,MinimumWidth=48,Resizable=DataGridViewTriState.True,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable};
   if(s=="До"||s=="После"||s=="Экономия")c.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
   grid.Columns.Add(c);
  }
  void LoadColumnWidths(){
   try{string f=Path.Combine(Core.Data,"columns.ini");if(!File.Exists(f))return;string[] values=File.ReadAllText(f).Split(',');for(int i=0;i<grid.Columns.Count&&i<values.Length;i++){int w;if(int.TryParse(values[i],out w))grid.Columns[i].Width=Math.Max(48,Math.Min(3000,w));}}
   catch(Exception e){Core.Log("Ширина столбцов: "+e.Message);}
  }
  void SaveColumnWidths(){try{File.WriteAllText(Path.Combine(Core.Data,"columns.ini"),string.Join(",",grid.Columns.Cast<DataGridViewColumn>().Select(c=>c.Width.ToString(CultureInfo.InvariantCulture))));}catch(Exception e){Core.Log("Ширина столбцов: "+e.Message);}}
  void SetCompression(bool active){
   compressionActive=active;progress.Value=0;percentLabel.Text="0%";
   progressArea.RowStyles[1].Height=active?28:0;shell.RowStyles[1].Height=active?70:42;progressTrack.Visible=active;shell.PerformLayout();
  }
  void Save(){Core.Save(q);}
  bool TrySave(){try{Save();return true;}catch(Exception e){Error("Не удалось сохранить очередь: "+e.Message);return false;}}
  void CheckTools(){bool ok=Core.Tools();toolsLabel.Text=ok?"● FFmpeg / FFprobe найдены":"● FFmpeg / FFprobe не найдены — см. README";toolsLabel.ForeColor=ok?Color.LightGreen:Color.Salmon;Buttons();}
  void RefreshRoots(){roots.Items.Clear();foreach(string p in q.Roots)roots.Items.Add(p);}
  void AddFolder(){using(var d=new FolderBrowserDialog{Description="Выберите корневую папку с игровыми клипами"}){if(d.ShowDialog()!=DialogResult.OK)return;string p=Path.GetFullPath(d.SelectedPath);if(!q.Roots.Contains(p,StringComparer.OrdinalIgnoreCase)){q.Roots.Add(p);RefreshRoots();TrySave();Buttons();}}}
  void RemoveFolder(){foreach(string p in roots.SelectedItems.Cast<string>().ToArray())q.Roots.Remove(p);RefreshRoots();TrySave();Buttons();}
  List<Job> Selected(){if(grid==null)return new List<Job>();return grid.SelectedRows.Cast<DataGridViewRow>().Where(r=>r.Tag is Job).Select(r=>(Job)r.Tag).Distinct().ToList();}
  void RefreshRows(){
   var selected=new HashSet<string>(Selected().Select(j=>j.Id));int first=-1;try{first=grid.FirstDisplayedScrollingRowIndex;}catch{}
   grid.SuspendLayout();grid.Rows.Clear();
   foreach(var j in q.Jobs){string saving=j.Before>0&&j.After>0?(100.0*(1-(double)j.After/j.Before)).ToString("F1")+"%":"—";
    int i=grid.Rows.Add(Path.GetFileName(j.Source),j.Codec+" / "+j.CQ+(j.Test?" (тест)":""),j.Before>0?SizeText(j.Before):"—",j.After>0?SizeText(j.After):"—",saving,j.State,j.Note);var r=grid.Rows[i];r.Tag=j;r.Cells[0].ToolTipText=j.Source;r.Cells[6].ToolTipText=(j.Note??"")+(string.IsNullOrEmpty(j.Output)?"":"\r\n"+j.Output);
    if(j.State=="Готов"||j.State=="Заменён"||j.State=="Тест готов")r.Cells[5].Style.ForeColor=Color.LightGreen;else if(j.State=="Ошибка"||j.State=="Проверить замену")r.Cells[5].Style.ForeColor=Color.Salmon;
   }
   grid.ClearSelection();foreach(DataGridViewRow r in grid.Rows)if(selected.Contains(((Job)r.Tag).Id))r.Selected=true;
   if(first>=0&&first<grid.Rows.Count)try{grid.FirstDisplayedScrollingRowIndex=first;}catch{}
   grid.ResumeLayout();UpdateStats();Buttons();
  }
  void UpdateStats(){
   var done=q.Jobs.Where(j=>!j.Test&&(j.State=="Готов"||j.State=="Заменён")).ToList();
   long pending=done.Where(j=>j.State=="Готов").Sum(j=>Math.Max(0,j.Before-j.After));long freed=done.Where(j=>j.State=="Заменён").Sum(j=>Math.Max(0,j.Before-j.After));
   statValues[0].Text=q.Jobs.Count.ToString("N0");statValues[1].Text=q.Jobs.Count(j=>j.State=="Ожидает").ToString("N0");
   statValues[2].Text=SizeText(pending);statValues[3].Text=SizeText(freed);int errors=q.Jobs.Count(j=>j.State=="Ошибка"||j.State=="Проверить замену");statValues[4].Text=errors.ToString("N0");statValues[4].ForeColor=errors>0?Color.Salmon:Fg;
  }
  void Buttons(){
   if(fast!=null)fast.Enabled=!busy;if(start==null||grid==null)return;var sel=Selected();bool available=Core.FFmpeg!=null&&Core.FFprobe!=null;
   if(checkNvenc!=null)checkNvenc.Enabled=!busy;start.Enabled=!busy&&available&&q.Jobs.Any(j=>j.State=="Ожидает");stop.Enabled=busy;scan.Enabled=!busy&&q.Roots.Count>0;
   add.Enabled=remove.Enabled=codec.Enabled=preset.Enabled=cq.Enabled=min.Enabled=!busy;
   test.Enabled=!busy&&sel.Count>0;if(apply!=null)apply.Enabled=!busy&&sel.Any(j=>j.State=="Ожидает"&&!j.Test);retry.Enabled=!busy&&sel.Any(j=>j.State=="Ошибка"||j.State=="Пропуск");forget.Enabled=!busy&&sel.Count>0;
   compare.Enabled=!busy&&available&&sel.Count==1&&!string.IsNullOrEmpty(sel[0].Output)&&File.Exists(sel[0].Output)&&File.Exists(sel[0].Source)&&sel[0].State!="Заменён";
   replace.Enabled=!busy&&sel.Any(j=>j.State=="Готов"&&!j.Test);
  }
  void BeginWork(){busy=true;cancel=new CancellationTokenSource();Buttons();}
  void EndWork(){busy=false;cancel.Dispose();cancel=null;SetCompression(false);RefreshRoots();RefreshRows();}
  void OnUI(Action a){if(!IsDisposed)Invoke(a);}
  void Report(string s,double p,bool updateBar=false){
   if(updateBar&&(DateTime.UtcNow-lastProgress).TotalMilliseconds<150&&p>0&&p<100)return;
   lastProgress=DateTime.UtcNow;if(!IsDisposed)BeginInvoke(new Action(()=>{if(!busy)return;status.Text=s;if(compressionActive&&updateBar){progress.Value=(int)Math.Max(0,Math.Min(100,p));percentLabel.Text=progress.Value+"%";}}));
  }
  void OpenLink(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception ex){Error(ex.Message);}}
  void ShowNvencError(Exception e){
   Core.Log("Проверка NVENC: "+e);
   using(var dialog=new NvencHelp(e.Message))dialog.ShowDialog(this);
  }
  void ProbeNvenc(string encoder,CancellationToken ct){
   Core.Run(Core.FFmpeg,new[]{"-hide_banner","-v","error","-nostdin","-f","lavfi","-i","color=size=1920x1080:rate=30","-frames:v","5","-c:v",encoder=="AV1"?"av1_nvenc":"hevc_nvenc","-f","null","-"},ct);
  }
  async void CheckNvenc(){
   if(!Core.Tools()){CheckTools();Error("Поместите ffmpeg.exe и ffprobe.exe в bin.");return;}
   string enc=CodecValue();BeginWork();var ct=cancel.Token;status.Text="Проверка NVENC "+enc+"…";
   try{
    string version=await Task.Run(()=>{var v=Core.Run(Core.FFmpeg,new[]{"-version"},ct).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();ProbeNvenc(enc,ct);return v;},ct);
    toolsLabel.Text=enc+" NVENC работает";toolsLabel.ForeColor=Color.LightGreen;status.Text="NVENC готов: "+(version??"FFmpeg");Info(enc+" NVENC успешно прошёл короткий тест кодирования.\r\n"+(version??""));
   }catch(OperationCanceledException){status.Text="Проверка отменена.";}
   catch(Exception e){toolsLabel.Text="NVENC: проверка не пройдена";toolsLabel.ForeColor=Color.Salmon;status.Text="Проверка NVENC не пройдена.";ShowNvencError(e);}
   finally{EndWork();}
  }
  string CodecValue(){return codec.SelectedIndex==0?"HEVC":"AV1";}
  Job NewJob(string src,int quality,bool isTest){var j=new Job{Id=Guid.NewGuid().ToString("N").Substring(0,12),Source=src,Codec=CodecValue(),CQ=quality,Preset=preset.Text,MinSaving=(int)min.Value,Test=isTest,State="Ожидает",Note=isTest?"Тест без замены оригинала":"Настройки зафиксированы"};try{j.Before=new FileInfo(src).Length;}catch{}return j;}
  async void Scan(){
   var dirs=q.Roots.ToArray();BeginWork();var ct=cancel.Token;status.Text="Сканирование папок…";
   try{
    var files=await Task.Run(()=>dirs.SelectMany(d=>Core.Scan(d,ct)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),ct);
    var known=new HashSet<string>(q.Jobs.Where(j=>!j.Test).Select(j=>j.Source),StringComparer.OrdinalIgnoreCase);
    // Replaced non-MP4 names should not be requeued.
    foreach(var j in q.Jobs.Where(j=>j.State=="Заменён"&&!string.IsNullOrEmpty(j.Output)))known.Add(j.Output);
    int added=0;foreach(string f in files)if(known.Add(f)){q.Jobs.Add(NewJob(f,(int)cq.Value,false));added++;}
    TrySave();status.Text="Добавлено: "+added+"; найдено: "+files.Count+". В очереди "+SizeText(q.Jobs.Where(j=>!j.Test&&j.State=="Ожидает").Sum(j=>j.Before))+"." ;
   }catch(OperationCanceledException){status.Text="Сканирование отменено.";}catch(Exception e){Error(e.Message);}finally{EndWork();}
  }
  void ApplySettings(){foreach(var j in Selected().Where(j=>j.State=="Ожидает"&&!j.Test)){j.Codec=CodecValue();j.CQ=(int)cq.Value;j.Preset=preset.Text;j.MinSaving=(int)min.Value;j.Note="Настройки обновлены";}TrySave();RefreshRows();}
  void AddTests(){
   var sources=Selected().Select(j=>j.Source).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
   if(sources.Count==0)return;
   if(MessageBox.Show(this,"Будет создано до "+(sources.Count*4)+" тестовых файлов рядом с оригиналами (без порога экономии и без удаления). Продолжить?","Тест качества",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
   foreach(string s in sources)foreach(int v in new[]{18,19,20,22}){
    if(!q.Jobs.Any(j=>j.Test&&j.Source.Equals(s,StringComparison.OrdinalIgnoreCase)&&j.Codec==CodecValue()&&j.Preset==preset.Text&&j.CQ==v))q.Jobs.Add(NewJob(s,v,true));
   }
   TrySave();RefreshRows();
   if(q.Jobs.Any(j=>!j.Test&&j.State=="Ожидает"))Info("Тесты добавлены. При запуске они будут обработаны первыми. Чтобы запустить только тесты, выделите их строки и используйте «Запустить / продолжить».");
  }
  async void Start(){
   if(!Core.Tools()){Error("Поместите ffmpeg.exe и ffprobe.exe в bin.");return;}
   var sel=Selected().Where(j=>j.State=="Ожидает").ToList();
   var jobs=(sel.Count>0?sel:q.Jobs.Where(j=>j.State=="Ожидает").ToList()).OrderByDescending(j=>j.Test).ToList();
   if(jobs.Count==0)return;
   if(MessageBox.Show(this,"Обработать "+jobs.Count+" заданий"+(sel.Count>0?" (выбранные)":" (вся очередь)")+"? Оригиналы останутся на месте. Для освобождения места потребуется отдельное подтверждение.","Запуск",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
   BeginWork();CancellationToken ct=cancel.Token;bool preflight=true;
   try{
    // Test actual hardware and driver before touching real files, for every selected codec.
    await Task.Run(()=>{foreach(string enc in jobs.Select(j=>j.Codec).Distinct()){
     Report("Проверка NVENC "+enc,0);
     ProbeNvenc(enc,ct);
    }},ct);
    ct.ThrowIfCancellationRequested();preflight=false;SetCompression(true);
    int k=0;
    foreach(var j in jobs){
     ct.ThrowIfCancellationRequested();k++;progress.Value=0;percentLabel.Text="0%";j.State="Обработка";j.Note="Задание "+k+" / "+jobs.Count;Save();RefreshRows();
     try{await Task.Run(()=>Core.ProcessJob(j,ct,(s,p)=>Report("["+k+"/"+jobs.Count+"] "+Path.GetFileName(j.Source)+" — "+s,s=="Проверка всех кадров"?100:p,s.StartsWith("Кодирование ")||s=="Проверка всех кадров")),ct);}
     catch(OperationCanceledException){j.State="Ожидает";j.Note="Остановлено";throw;}
     finally{Save();RefreshRows();}
    }
    int errors=jobs.Count(j=>j.State=="Ошибка");status.Text=errors>0?"Обработка завершена с ошибками: "+errors+". Подробности в таблице и журнале.":"Обработка завершена. Проверьте клипы перед заменой.";
   }catch(OperationCanceledException){status.Text="Остановлено. Очередь сохранена.";}
   catch(Exception e){if(preflight){ShowNvencError(e);status.Text="Проверка NVENC не пройдена; очередь сохранена.";}else{Error(e.Message);status.Text="Обработка остановлена.";}}
   finally{EndWork();}
  }
  void Retry(){foreach(var j in Selected().Where(j=>j.State=="Ошибка"||j.State=="Пропуск")){j.State="Ожидает";j.Note="Повтор";}TrySave();RefreshRows();}
  void Forget(){
   var sel=Selected();if(sel.Count==0)return;
   if(sel.Any(j=>j.State=="Проверить замену"||j.State=="Замена")){Info("Сначала проверьте резервные копии вручную; записи незавершённых замен не удаляются.");return;}
   if(MessageBox.Show(this,"Убрать "+sel.Count+" записей из очереди? Файлы на диске не удаляются.","Очередь",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
   foreach(var j in sel)q.Jobs.Remove(j);TrySave();RefreshRows();
  }
  async void Replace(){
   var jobs=Selected().Where(j=>j.State=="Готов"&&!j.Test).ToList();if(jobs.Count==0)return;
   long savings=jobs.Sum(j=>Math.Max(0,j.Before-j.After));
   if(MessageBox.Show(this,"ВНИМАНИЕ: "+jobs.Count+" исходных клипов будут необратимо удалены после повторной сверки SHA-256 и безопасной замены. Освободится около "+SizeText(savings)+". Имена и папки сохраняются, расширение станет MP4.\r\n\r\nВы проверили качество изображения, звук и импорт в монтажную программу?","Подтвердите удаление оригиналов",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
   using(var d=new ConfirmForm()){if(d.ShowDialog(this)!=DialogResult.OK)return;}
   BeginWork();var ct=cancel.Token;int done=0;
   try{
    foreach(var j in jobs){ct.ThrowIfCancellationRequested();status.Text="Повторная проверка: "+j.Source;
     try{await Task.Run(()=>Core.ReplaceOriginal(j,ct,()=>OnUI(Save)),ct);done++;}
     catch(OperationCanceledException){throw;}
     catch(Exception e){j.Note=e.Message;Core.Log(e.ToString());}
     Save();RefreshRows();
    }
    status.Text="Заменено: "+done+" / "+jobs.Count+".";
   }catch(OperationCanceledException){status.Text="Замена остановлена. Выполнено: "+done;}catch(Exception e){Error(e.Message);}finally{EndWork();}
  }
  void Compare(){var s=Selected();if(s.Count!=1||string.IsNullOrEmpty(s[0].Output)||!File.Exists(s[0].Source)||!File.Exists(s[0].Output)){Info("Выберите один готовый результат.");return;}using(var form=new CompareForm(s[0]))form.ShowDialog(this);}
 }
 public class NvencHelp:Form {
  public const string DriverUrl="https://www.nvidia.com/download/driverResults.aspx/288950/en-us/1000/";
  public const string FFmpegUrl="https://github.com/GyanD/codexffmpeg/releases/tag/8.0.1";
  public NvencHelp(string raw){
   UiTheme.FormStyle(this);Text="Проверка кодировщика NVIDIA";StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(740,500);MinimumSize=new Size(700,470);
   var lay=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(18)};
   lay.RowStyles.Add(new RowStyle(SizeType.Absolute,42));lay.RowStyles.Add(new RowStyle(SizeType.Absolute,155));lay.RowStyles.Add(new RowStyle(SizeType.Percent,100));lay.RowStyles.Add(new RowStyle(SizeType.Absolute,58));Controls.Add(lay);
   var versions=Regex.Match(raw,@"Required:\s*([\d.]+)\s+Found:\s*([\d.]+)",RegexOptions.IgnoreCase);
   var driver=Regex.Match(raw,@"minimum required Nvidia driver for nvenc is\s+([\d.]+)",RegexOptions.IgnoreCase);
   bool mismatch=versions.Success||raw.IndexOf("Driver does not support the required nvenc API",StringComparison.OrdinalIgnoreCase)>=0;
   string heading=mismatch?"Несовместимый драйвер NVIDIA":"NVENC не удалось запустить";
   string tip=mismatch?
    (versions.Success?"FFmpeg требует API "+versions.Groups[1].Value+", драйвер предоставляет "+versions.Groups[2].Value+".\r\n":"FFmpeg и драйвер используют разные версии NVENC API.\r\n")+
    (driver.Success?"Требуется драйвер NVIDIA "+driver.Groups[1].Value+" или новее.\r\n":"Обновите драйвер NVIDIA до совместимой версии.\r\n")+
    "Для RTX 4070 можно установить 621.47 или новее либо попробовать FFmpeg 8.0.1 (заменить все EXE из bin), затем повторить проверку. Очередь и исходники не тронуты.":
    "Проверьте драйвер NVIDIA, наличие нужного кодировщика в сборке FFmpeg и доступность видеокарты. Исходники не тронуты. Подробности ниже и в compressor.log.";
   lay.Controls.Add(new Label{Text=heading,Dock=DockStyle.Fill,ForeColor=Color.Salmon,Font=UiFont.Make(16,true)},0,0);
   lay.Controls.Add(new Label{Text=tip,Dock=DockStyle.Fill,Font=UiFont.Make(10),ForeColor=UiTheme.Text},0,1);
   lay.Controls.Add(new TextBox{Text=raw,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,Dock=DockStyle.Fill,BackColor=UiTheme.Surface,ForeColor=UiTheme.Muted,BorderStyle=BorderStyle.FixedSingle,Font=new Font("Consolas",9)},0,2);
   var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,Padding=new Padding(0,5,0,0)};
   var driverBtn=Make("Драйвер NVIDIA",()=>Open(DriverUrl));var ff=Make("FFmpeg 8.0.1",()=>Open(FFmpegUrl));var copy=Make("Копировать ошибку",()=>{try{Clipboard.SetText(raw);}catch{}});var close=Make("Закрыть",()=>Close());buttons.Controls.AddRange(new Control[]{driverBtn,ff,copy,close});lay.Controls.Add(buttons,0,3);CancelButton=close;
  }
  Button Make(string text,Action click){var b=new SoftButton{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(13,6,13,6),MinimumSize=new Size(0,36),Margin=new Padding(3)};UiTheme.ButtonStyle(b);b.Click+=(s,e)=>click();return b;}
  static void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){MessageBox.Show(e.Message);}}
 }
 public class ConfirmForm:Form {
  public ConfirmForm(){UiTheme.FormStyle(this);Text="Последнее подтверждение";StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ClientSize=new Size(510,145);var label=new Label{Text="Введите УДАЛИТЬ, чтобы подтвердить необратимое удаление оригиналов:",Left=12,Top=12,Width=480,Height=40};var t=new TextBox{Left=12,Top=56,Width=480};var b=new Button{Text="Подтвердить",Left=350,Top=97,Width=142,Enabled=false,DialogResult=DialogResult.OK};var x=new Button{Text="Отмена",Left=235,Top=97,Width=105,DialogResult=DialogResult.Cancel};t.TextChanged+=(s,e)=>b.Enabled=t.Text=="УДАЛИТЬ";t.BackColor=UiTheme.Surface;t.ForeColor=UiTheme.Text;UiTheme.ButtonStyle(b);UiTheme.ButtonStyle(x);Controls.AddRange(new Control[]{label,t,b,x});CancelButton=x;}
 }
 public class CompareForm:Form {
  Job job;PictureBox left,right;NumericUpDown time;Button frame;Label state;CancellationTokenSource cts;bool working;
  public CompareForm(Job j){
   UiTheme.FormStyle(this);job=j;Text="Сравнение — "+Path.GetFileName(j.Source);Width=1250;Height=740;MinimumSize=new Size(850,500);StartPosition=FormStartPosition.CenterParent;
   var l=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4,Padding=new Padding(8)};l.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));l.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));l.RowStyles.Add(new RowStyle(SizeType.Absolute,38));l.RowStyles.Add(new RowStyle(SizeType.Percent,100));l.RowStyles.Add(new RowStyle(SizeType.Absolute,48));l.RowStyles.Add(new RowStyle(SizeType.Absolute,36));Controls.Add(l);
   l.Controls.Add(new Label{Text="Оригинал · "+new FileInfo(j.Source).Length.ToString("N0")+" байт",Dock=DockStyle.Fill},0,0);l.Controls.Add(new Label{Text=j.Codec+" CQ "+j.CQ+" · "+new FileInfo(j.Output).Length.ToString("N0")+" байт",Dock=DockStyle.Fill},1,0);
   left=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};right=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};l.Controls.Add(left,0,1);l.Controls.Add(right,1,1);
   var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};bar.Controls.Add(new Label{Text="Момент (сек):",AutoSize=true,Padding=new Padding(0,7,0,0)});time=new NumericUpDown{DecimalPlaces=2,Minimum=0,Maximum=(decimal)Math.Max(0,j.Duration-.05),Increment=.5M,Width=100};time.Value=Math.Min(time.Maximum,(decimal)(j.Duration/2));bar.Controls.Add(time);
   frame=new Button{Text="Показать кадры",AutoSize=true};UiTheme.ButtonStyle(frame);time.BackColor=UiTheme.Surface;time.ForeColor=UiTheme.Text;frame.Click+=(s,e)=>Extract();bar.Controls.Add(frame);
   foreach(var p in new[]{new{Label="Открыть оригинал",Path=j.Source},new{Label="Открыть результат",Path=j.Output}}){var b=new Button{Text=p.Label,AutoSize=true};UiTheme.ButtonStyle(b);string path=p.Path;b.Click+=(s,e)=>{try{if(Core.FFplay!=null)Process.Start(new ProcessStartInfo(Core.FFplay,Core.Args(new[]{"-autoexit",path})){UseShellExecute=false});else Process.Start(path);}catch(Exception ex){MessageBox.Show(ex.Message);}};bar.Controls.Add(b);}
   l.Controls.Add(bar,0,2);l.SetColumnSpan(bar,2);state=new Label{Text="Сравнение кадров по одному моменту времени. Для динамики откройте оба видео.",Dock=DockStyle.Fill};l.Controls.Add(state,0,3);l.SetColumnSpan(state,2);
   Shown+=(s,e)=>Extract();FormClosing+=(s,e)=>{if(working){e.Cancel=true;cts.Cancel();}};FormClosed+=(s,e)=>{if(left.Image!=null)left.Image.Dispose();if(right.Image!=null)right.Image.Dispose();};
  }
  async void Extract(){
   if(working)return;working=true;frame.Enabled=false;cts=new CancellationTokenSource();var ct=cts.Token;string seconds=time.Value.ToString(CultureInfo.InvariantCulture);string a=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png"),b=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");state.Text="Извлечение кадров…";
   try{
    await Task.Run(()=>{foreach(var p in new[]{new[]{job.Source,a},new[]{job.Output,b}})Core.Run(Core.FFmpeg,new[]{"-hide_banner","-v","error","-nostdin","-n","-ss",seconds,"-i",p[0],"-map","0:v:0","-frames:v","1","-c:v","png","-threads","1",p[1]},ct);},ct);
    using(var x=Image.FromFile(a))using(var y=Image.FromFile(b)){if(left.Image!=null)left.Image.Dispose();if(right.Image!=null)right.Image.Dispose();left.Image=new Bitmap(x);right.Image=new Bitmap(y);}
    state.Text="Кадры на "+seconds+" с. Изображения масштабированы только для предпросмотра; исходники не меняются.";
   }catch(Exception e){state.Text=e is OperationCanceledException?"Остановлено":e.Message;}
   finally{foreach(string p in new[]{a,b})try{File.Delete(p);}catch{}cts.Dispose();working=false;frame.Enabled=true;}
  }
 }
}

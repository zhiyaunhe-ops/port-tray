using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PortTray {
    internal sealed class Window : Form {
        internal static readonly Color Ink=Color.FromArgb(28,45,53), Teal=Color.FromArgb(1,105,101), Muted=Color.FromArgb(81,101,107), Pale=Color.FromArgb(234,246,243);
        readonly TextBox search=new TextBox(), detail=new TextBox();
        readonly DataGridView grid=new DataGridView();
        readonly Label status=new Label(), detailTitle=new Label();
        readonly Button reload=new Button(), open=new Button(), stop=new Button();
        readonly CheckBox extra=new CheckBox();
        readonly List<Button> nav=new List<Button>();
        readonly Action<string> launchBrowser;
        readonly HashSet<string> starting=new HashSet<string>();
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        static readonly Color LinkBlue=Color.FromArgb(0,88,172);
        string section=Inventory.Registered; Inventory data; List<Entry> visible=new List<Entry>();
        bool busy, updating, portsExtra, startsExtra;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,string s);
        static Font Face(float sz,FontStyle style) {return new Font("Microsoft YaHei UI",sz,style);}
        static Panel Band(int height, Color color) {return new Panel{Height=height,Dock=DockStyle.Top,BackColor=color};}
        internal static void ButtonStyle(Button b, string label, bool primary) {
            b.Text=label; b.FlatStyle=FlatStyle.Flat; b.FlatAppearance.BorderSize=0; b.BackColor=primary?Teal:Pale;
            b.ForeColor=primary?Color.White:Teal; b.Font=Face(9,FontStyle.Bold); b.Cursor=Cursors.Hand; b.UseVisualStyleBackColor=false;
        }
        static Label LabelAt(Control parent,string text,int x,int y,float size,bool bold) {
            var l=new Label{Text=text,AutoSize=true,Location=new Point(x,y),ForeColor=Ink,Font=Face(size,bold?FontStyle.Bold:FontStyle.Regular)};
            parent.Controls.Add(l); return l;
        }
        public Window(Icon icon) : this(icon,url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true})) {}
        internal Window(Icon icon,Action<string> launchBrowser) {
            this.launchBrowser=launchBrowser;
            SuspendLayout(); Text="端口与后台"; Icon=icon; Font=Face(10,FontStyle.Regular); BackColor=Color.White; ForeColor=Ink;
            AutoScaleMode=AutoScaleMode.None; ClientSize=new Size(1040,680); MinimumSize=new Size(760,540);
            StartPosition=FormStartPosition.CenterScreen;
            var head=Band(64,Color.White); LabelAt(head,Text,24,12,20,true);
            ButtonStyle(reload,"刷新",true); reload.SetBounds(928,15,86,33); reload.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            head.Width=ClientSize.Width; head.Controls.Add(reload); reload.Click+=(s,e)=>LoadNow();
            var tabs=Band(45,Color.White); int left=24;
            foreach(string group in new[]{Inventory.Registered,Inventory.Apps,Inventory.Ports,Inventory.Starts,Inventory.Billion}) {
                var b=new Button{Tag=group}; ButtonStyle(b,group,false); b.SetBounds(left,3,group==Inventory.Billion?145:98,34); left+=b.Width+5;
                b.Click+=(s,e)=>SelectGroup((string)b.Tag); tabs.Controls.Add(b); nav.Add(b);
            }
            var tools=Band(54,Color.FromArgb(246,248,248)); tools.Width=ClientSize.Width;
            var caption=LabelAt(tools,"筛选",25,16,9,true); caption.ForeColor=Muted;
            search.SetBounds(72,13,420,28); search.Font=Face(10,FontStyle.Regular); search.BorderStyle=BorderStyle.FixedSingle;
            search.AccessibleName="按名称、PID、端口或脚本筛选"; tools.Controls.Add(search); search.TextChanged+=(s,e)=>Apply();
            search.HandleCreated+=(s,e)=>SendMessage(search.Handle,0x1501,IntPtr.Zero,"名称、PID、端口或脚本路径");
            extra.AutoSize=true; extra.Location=new Point(730,16); extra.Anchor=AnchorStyles.Top|AnchorStyles.Right; tools.Controls.Add(extra);
            extra.CheckedChanged+=(s,e)=>{if(updating)return; if(section==Inventory.Ports)portsExtra=extra.Checked; if(section==Inventory.Starts)startsExtra=extra.Checked; Apply();};
            grid.Dock=DockStyle.Fill; grid.BackgroundColor=Color.White; grid.BorderStyle=BorderStyle.None; grid.RowHeadersVisible=false;
            grid.AllowUserToAddRows=false; grid.AllowUserToDeleteRows=false; grid.AllowUserToResizeRows=false; grid.ReadOnly=true; grid.MultiSelect=false;
            grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect; grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            grid.VirtualMode=true; grid.EnableHeadersVisualStyles=false; grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight=36; grid.RowTemplate.Height=32; grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None; grid.GridColor=Color.FromArgb(231,237,237);
            grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(246,248,248),ForeColor=Muted,Font=Face(9,FontStyle.Bold),Padding=new Padding(8,0,0,0)};
            grid.DefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.White,ForeColor=Ink,SelectionBackColor=Pale,SelectionForeColor=Ink,Padding=new Padding(8,0,0,0)};
            foreach(var item in new[]{new {N="名称",W=27},new {N="PID",W=8}, new {N="端口",W=27},new {N="状态",W=12},new {N="来源",W=26}}) {
                var c=new DataGridViewTextBoxColumn{HeaderText=item.N,FillWeight=item.W,MinimumWidth=50,SortMode=DataGridViewColumnSortMode.NotSortable};grid.Columns.Add(c);
            }
            grid.CellValueNeeded+=(s,e)=>{if(e.RowIndex<0||e.RowIndex>=visible.Count)return; var r=visible[e.RowIndex];
                string state=starting.Contains(r.StartPanelId)?"等待网页就绪":r.Status;
                e.Value=new[]{r.Name,r.Pid>0?r.Pid.ToString():"—",r.Value,state,r.Source}[e.ColumnIndex];};
            grid.CellContentClick+=(s,e)=>{if(e.ColumnIndex==0&&e.RowIndex>=0&&e.RowIndex<visible.Count)OpenPanel(visible[e.RowIndex]);};
            grid.KeyDown+=(s,e)=>{var r=Selected();if(e.KeyCode==Keys.Enter&&r!=null&&r.HasPanel){e.SuppressKeyPress=true;OpenPanel(r);}};
            grid.CellToolTipTextNeeded+=(s,e)=>{if(e.ColumnIndex!=0||e.RowIndex<0||e.RowIndex>=visible.Count)return;
                var r=visible[e.RowIndex];if(r.HasPanel)e.ToolTipText=r.Url!=null?"打开 "+r.Url:"启动面板，网页就绪后打开";};
            grid.SelectionChanged+=(s,e)=>{if(!updating) ShowDetail();};
            var foot=new Panel{Dock=DockStyle.Bottom,Height=28,BackColor=Color.White};
            status.Dock=DockStyle.Fill; status.TextAlign=ContentAlignment.MiddleLeft;status.Padding=new Padding(22,0,0,0);status.ForeColor=Muted;foot.Controls.Add(status);
            status.Click+=(s,e)=>{if(data!=null&&data.Warnings.Count>0)MessageBox.Show(this,String.Join("\n",data.Warnings),"部分数据未读取");};
            var info=new Panel{Dock=DockStyle.Bottom,Height=153,BackColor=Color.FromArgb(244,248,248),Width=ClientSize.Width};
            detailTitle.SetBounds(24,9,660,23);detailTitle.Font=Face(10,FontStyle.Bold);detailTitle.ForeColor=Ink;detailTitle.AutoEllipsis=true;
            detailTitle.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right; info.Controls.Add(detailTitle);
            var actions=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Anchor=AnchorStyles.Top|AnchorStyles.Right};
            actions.SetBounds(754,6,260,32);info.Controls.Add(actions);
            ButtonStyle(stop,"停止…",false);stop.ForeColor=Color.FromArgb(140,61,40);stop.Size=new Size(86,28);stop.Margin=Padding.Empty;actions.Controls.Add(stop);
            ButtonStyle(open,"打开面板 ↗",false);open.Size=new Size(120,28);open.Margin=new Padding(0,0,4,0);actions.Controls.Add(open);
            open.Click+=(s,e)=>OpenPanel(Selected());
            stop.Click+=async(s,e)=>{var r=Selected();if(r==null||r.Id==null)return;stop.Enabled=false;
                try{var plan=await Task.Run(()=>Shutdown.Run(r.Id,null));if(IsDisposed)return;
                    if(MessageBox.Show(this,plan.description,"停止已登记任务 · "+r.Name,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                        await Task.Run(()=>Shutdown.Run(r.Id,plan.target));if(!IsDisposed)LoadNow();}
                }catch(Exception ex){if(!IsDisposed)MessageBox.Show(this,ex.Message,"未能停止");}finally{if(!IsDisposed)stop.Enabled=true;}};
            detail.SetBounds(24,38,990,107);detail.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
            detail.BorderStyle=BorderStyle.None;detail.BackColor=info.BackColor;detail.ForeColor=Ink;detail.Multiline=true;detail.ReadOnly=true;
            detail.ScrollBars=ScrollBars.Vertical;detail.AccessibleName="所选条目的追踪详情";info.Controls.Add(detail);
            Controls.Add(grid);Controls.Add(info);Controls.Add(foot);Controls.Add(tools);Controls.Add(tabs);Controls.Add(head);
            KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.F5){LoadNow();e.Handled=true;}else if(e.Control&&e.KeyCode==Keys.F){search.Focus();search.SelectAll();e.Handled=true;}else if(e.KeyCode==Keys.Escape){Close();e.Handled=true;}};
            ResumeLayout(true);
            // Bounds above are logical 96-DPI units. A pre-existing PowerShell host
            // may report 96 for WinForms' initial autoscale pass even on a 192-DPI screen.
            int dpi=(int)Dpi.GetDpiForWindow(Handle);
            if(dpi!=96)Scale(new SizeF(dpi/96f,dpi/96f));
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(dpi,dpi);
            SizeGrid();
            DpiChanged+=(s,e)=>BeginInvoke(new Action(SizeGrid));
            SelectGroup(section);
        }
        void SizeGrid(){
            float z=Dpi.GetDpiForWindow(Handle)/96f;
            int h=(int)Math.Round(34*z);grid.RowTemplate.Height=h;grid.ColumnHeadersHeight=(int)Math.Round(36*z);
            foreach(DataGridViewRow row in grid.Rows)row.Height=h;
        }
        public void SelectGroup(string group) {
            section=group;updating=true;
            foreach(var b in nav){bool active=(string)b.Tag==group;b.BackColor=active?Pale:Color.White;b.ForeColor=active?Teal:Muted;}
            extra.Visible=group==Inventory.Ports||group==Inventory.Starts;
            extra.Text=group==Inventory.Ports?"含已连接等 TCP 状态":"含 Windows 系统任务与服务";
            extra.Checked=group==Inventory.Ports?portsExtra:startsExtra;
            grid.Columns[2].HeaderText=group==Inventory.Starts?"启动类型":group==Inventory.Ports?"本地端点":group==Inventory.Registered?"端口 / 类型":"端口";
            grid.Columns[4].HeaderText=group==Inventory.Starts?"启动程序 / 脚本":group==Inventory.Billion?"入口":group==Inventory.Registered?"用途":"启动线索";
            updating=false; Apply();
        }
        public async void LoadNow() {
            if(busy)return;busy=true;reload.Enabled=false;status.Text="正在读取本机端口、进程和启动项…";
            try{var snapshot=await Task.Run(()=>Inventory.ReadLocal()); if(!IsDisposed)Present(snapshot);}
            catch(Exception ex){if(!IsDisposed)status.Text="读取失败："+ex.Message;}
            finally{busy=false;if(!IsDisposed)reload.Enabled=true;}
        }
        internal void Present(Inventory snapshot){data=snapshot; Apply();}
        internal void Filter(string text){search.Text=text;}
        internal int VisibleRows {get{return visible.Count;}}
        void Apply() {
            if(updating)return; var previous=Selected(); string term=search.Text.Trim();
            var q=data==null?Enumerable.Empty<Entry>():data.Rows.Where(r=>r.Group==section);
            if(section==Inventory.Ports&&!portsExtra || section==Inventory.Starts&&!startsExtra)q=q.Where(r=>!r.Secondary);
            int number;
            if(Int32.TryParse(term,out number)) q=q.Where(r=>r.Port==number||r.Pid==number||System.Text.RegularExpressions.Regex.IsMatch(r.Value,@"(?<!\d)"+number+@"(?!\d)"));
            else if(term.Length>0)q=q.Where(r=>r.SearchText.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
            if(section==Inventory.Ports)q=q.OrderBy(r=>r.Port).ThenBy(r=>r.Value);
            else if(section==Inventory.Apps)q=q.OrderByDescending(r=>r.Status=="有端口").ThenBy(r=>r.Name).ThenBy(r=>r.Pid);
            else if(section==Inventory.Starts)q=q.OrderBy(r=>r.Value=="计划任务"?0:r.Value=="登录启动"?1:2).ThenBy(r=>r.Name);
            else q=q.OrderBy(r=>r.Name.StartsWith("DSH +")?0:1).ThenBy(r=>r.Name);
            var next=q.ToList();updating=true; visible=next;grid.RowCount=visible.Count;
            for(int i=0;i<visible.Count;i++){
                bool link=grid[0,i] is DataGridViewLinkCell;
                if(visible[i].HasPanel&&!link)
                    grid[0,i]=new DataGridViewLinkCell{LinkColor=LinkBlue,ActiveLinkColor=LinkBlue,VisitedLinkColor=LinkBlue,TrackVisitedState=false,LinkBehavior=LinkBehavior.AlwaysUnderline};
                else if(!visible[i].HasPanel&&link)grid[0,i]=new DataGridViewTextBoxCell();
            }
            if(visible.Count>0) {int old=previous==null?-1:visible.FindIndex(r=>r.Name==previous.Name&&r.Pid==previous.Pid&&r.Value==previous.Value&&r.Detail==previous.Detail);
                grid.CurrentCell=grid[0,Math.Max(0,old)];} grid.Invalidate();updating=false;ShowDetail();
            if(data!=null) {
                status.Text=visible.Count+" 项    ·    更新于 "+data.Time.ToString("HH:mm:ss")+(data.Warnings.Count==0?"":"    ·    部分数据未读取（点击查看）");
                status.Cursor=data.Warnings.Count==0?Cursors.Default:Cursors.Hand;
            }
        }
        Entry Selected(){int i=grid.CurrentCell==null?-1:grid.CurrentCell.RowIndex; return i>=0&&i<visible.Count?visible[i]:null;}
        async void OpenPanel(Entry r) {
            if(r==null||!r.HasPanel)return;
            string id=r.StartPanelId;
            if(id!=null&&!starting.Add(id))return;
            try{
                string url=r.Url;
                if(id!=null){
                    var record=data.Rows.Single(x=>x.Group==Inventory.Registered&&x.Id==id).Registration;
                    status.Text="正在准备 "+record.name+"，等待网页就绪…";grid.Invalidate();ShowDetail();
                    var token=lifetime.Token;
                    url=await Task.Run(()=>PanelLauncher.Ready(record,token),token);
                }
                if(!IsDisposed){launchBrowser(url);if(id!=null)LoadNow();}
            }catch(OperationCanceledException){}catch(Exception ex){
                if(!IsDisposed)status.Text="未能打开面板："+ex.Message;
            }finally{if(id!=null){starting.Remove(id);if(!IsDisposed){grid.Invalidate();ShowDetail();}}}
        }
        protected override void OnFormClosed(FormClosedEventArgs e){lifetime.Cancel();base.OnFormClosed(e);}
        void ShowDetail() {
            var r=Selected(); detailTitle.Text=r==null?(data==null?"":"没有匹配项"):r.Name;detail.Text=r==null?"":r.Detail;
            detail.SelectionStart=0;detail.SelectionLength=0;detail.ScrollToCaret();open.Visible=r!=null&&r.HasPanel;
            bool waiting=r!=null&&starting.Contains(r.StartPanelId);
            open.Enabled=!waiting;open.Text=waiting?"等待网页就绪…":r!=null&&r.Url==null&&r.StartPanelId!=null?"启动并打开":"打开面板 ↗";
            stop.Visible=r!=null&&r.Id!=null&&(r.StopMode=="process"||r.StopMode=="task");
            stop.Enabled=stop.Visible&&r.Status=="运行中";
        }
    }
}

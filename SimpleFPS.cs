using System;

using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("SimpleFPS")]
[assembly: System.Reflection.AssemblyProduct("SimpleFPS")]
[assembly: System.Reflection.AssemblyVersion("2.1.2.0")]
// Eventos de apresentação do DirectX. Estruturas do Windows de 64 bits.
class Medidor : IDisposable {
    readonly string Nome = "SimpleFPS.DirectX."+Process.GetCurrentProcess().Id;
    [StructLayout(LayoutKind.Explicit, Size=512)]
    class Propriedades {
        [FieldOffset(0)] public int tamanho = 512;
        [FieldOffset(40)] public int relogio = 1;
        [FieldOffset(44)] public int flags = 0x20000;
        [FieldOffset(48)] public int kb = 16;
        [FieldOffset(52)] public int minimo = 4;
        [FieldOffset(56)] public int maximo = 32;
        [FieldOffset(64)] public int modo = 0x100 | 0x10000000;
        [FieldOffset(68)] public int segundos = 1;
        [FieldOffset(116)] public int nome = 120;
    }
    [StructLayout(LayoutKind.Explicit, Size=448)]
    class Leitura {
        [FieldOffset(8)] public IntPtr nome;
        // evntcons.h: EVENT_RECORD com o mesmo relógio QPC de Stopwatch.
        const int REAL_TIME=0x00000100, RAW_TIMESTAMP=0x00001000, EVENT_RECORD=0x10000000;
        [FieldOffset(28)] public int modo = REAL_TIME | RAW_TIMESTAMP | EVENT_RECORD;
        [FieldOffset(424)] public IntPtr evento;
    }
    delegate void Evento(IntPtr registro);
    [DllImport("advapi32.dll")] static extern uint StartTraceW(out ulong id, [MarshalAs(UnmanagedType.LPWStr)] string nome, [In,Out] Propriedades p);
    [DllImport("advapi32.dll")] static extern uint ControlTraceW(ulong id, [MarshalAs(UnmanagedType.LPWStr)] string nome, [In,Out] Propriedades p, int comando);
    [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong id, ref Guid g,int ligar,byte nivel,ulong palavras,ulong todas,int tempo,IntPtr op);
    [DllImport("advapi32.dll",SetLastError=true)] static extern ulong OpenTraceW([In,Out] Leitura l);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] h,int n,IntPtr inicio,IntPtr fim);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong h);
    ulong sessao, leitor = ulong.MaxValue;
    Evento callback;
    struct Inicio {
        public long cadeia;
        public int fim;
    }
    readonly Dictionary<int,Inicio> pendentes=new Dictionary<int,Inicio>();
    readonly Dictionary<long,Queue<long>> quadros=new Dictionary<long,Queue<long>>();
    readonly List<long> vazias=new List<long>();
    int processo;
    long desde, corte, ultimo, eventos, aceitos;
    volatile int retorno=-1;
    uint flush;
    string resumo="Aguardando eventos do jogo.";
    public string Diagnostico() {
        lock(quadros) {
            return resumo+"\nEventos recebidos com o app em foco: "+eventos+
                "\nLeitor ETW: "+(retorno==-1?"ativo":"encerrado, código "+retorno)+
                "\nCódigo de atualização: "+flush+" (0 indica sucesso)";
        }
    }
    public void Iniciar() {
        ulong id;
        uint erro = StartTraceW(out id,Nome,new Propriedades());
        Verificar(erro);
        sessao=id;
        foreach(string s in new[]{"CA11C036-0102-4A2D-A6AD-F03CFED5D3C9","783ACA0A-790E-4D7F-8451-AA850511C6B9"}) {
            Guid g=new Guid(s);
            Verificar(EnableTraceEx2(id,ref g,1,0,0x8000000000000002UL,0,0,IntPtr.Zero));
        }
        callback=Contar;
        var l=new Leitura { nome=Marshal.StringToHGlobalUni(Nome), evento=Marshal.GetFunctionPointerForDelegate(callback) };
        try {
            leitor=OpenTraceW(l);
            if(leitor==ulong.MaxValue) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        } finally { Marshal.FreeHGlobal(l.nome); }
        ulong h=leitor;
        var thread=new System.Threading.Thread(new System.Threading.ThreadStart(delegate {
            retorno=(int)ProcessTrace(new[]{h},1,IntPtr.Zero,IntPtr.Zero);
            GC.KeepAlive(callback);
        }));
        thread.IsBackground=true;
        thread.Start();
    }
    static void Verificar(uint erro) {
        if(erro!=0) throw new System.ComponentModel.Win32Exception((int)erro);
    }
    // EVENT_RECORD. O tamanho do ponteiro depende do jogo, inclusive em Windows x64.
    internal void Contar(IntPtr r) {
        int pid=Marshal.ReadInt32(r,12);
        int tipo=(ushort)Marshal.ReadInt16(r,40);
        uint fonte=(uint)Marshal.ReadInt32(r,24);
        bool antigo=fonte==0x783aca0a;
        if(antigo ? (tipo!=1 && tipo!=2) :
           (fonte!=0xca11c036 || (tipo!=42 && tipo!=43 && tipo!=55 && tipo!=56))) return;
        long t=Marshal.ReadInt64(r,16);
        lock(quadros) {
            if(pid!=processo || t<desde || pid==0) return;
            eventos++;
            int thread=Marshal.ReadInt32(r,8);
            int bytes=(ushort)Marshal.ReadInt16(r,86);
            IntPtr dados=Marshal.ReadIntPtr(r,96);
            if(dados==IntPtr.Zero) return;
            if(tipo==42 || tipo==55 || tipo==1) {
                pendentes.Remove(thread);
                int n=(Marshal.ReadInt16(r,4)&0x20)!=0 ? 4 : 8;
                if(bytes<n+4) return;
                int flags=Marshal.ReadInt32(dados,n);
                if((flags & (antigo ? 4 : 1))!=0) return;
                long id=n==4 ? (long)(uint)Marshal.ReadInt32(dados) : Marshal.ReadInt64(dados);
                pendentes[thread]=new Inicio { cadeia=id, fim=tipo+1 };
                return;
            }
            Inicio inicio;
            if(!pendentes.TryGetValue(thread,out inicio) || inicio.fim!=tipo) return;
            pendentes.Remove(thread);
            // Só aceita Present concluído com S_OK.
            if(bytes<4 || Marshal.ReadInt32(dados)!=0) return;
            Queue<long> fila;
            if(!quadros.TryGetValue(inicio.cadeia,out fila))
                quadros[inicio.cadeia]=fila=new Queue<long>();
            fila.Enqueue(t);
            aceitos++;
        }
    }
    public string Ler(int pid) {
        long agora=Stopwatch.GetTimestamp();
        // Solicita os eventos pendentes. A leitura usa o corte anterior para
        // permitir que a thread do ETW processe o lote recém-solicitado.
        flush=ControlTraceW(sessao,null,new Propriedades(),3);
        // Uma falha de flush não invalida os lotes automáticos do ETW.
        string fps=Amostra(pid,agora);
        lock(quadros) {
            if(pid!=0 && agora-desde>=2*Stopwatch.Frequency)
                resumo="Última janela ativa por 2 s ou mais\nPID: "+pid+"    FPS: "+fps+
                    "\nApresentações aceitas desde o foco: "+aceitos;
        }
        return fps;
    }
    internal string Amostra(int pid,long agora) {
        lock(quadros) {
            long fim=corte;
            corte=agora;
            if(pid!=processo || pid==0) {
                aceitos=0;
                processo=pid;
                desde=agora;
                ultimo=0;
                pendentes.Clear();
                quadros.Clear();
                return "--";
            }
            long segundo=Stopwatch.Frequency;
            if(fim-desde<segundo) return "--";
            int maior=0;
            vazias.Clear();
            foreach(var par in quadros) {
                var fila=par.Value;
                while(fila.Count>0 && fila.Peek()<=fim-segundo) fila.Dequeue();
                if(fila.Count==0) { vazias.Add(par.Key); continue; }
                int total=0;
                foreach(long t in fila) {
                    if(t>fim) break;
                    ultimo=Math.Max(ultimo,t);
                    total++;
                }
                maior=Math.Max(maior,total);
            }
            foreach(long id in vazias) quadros.Remove(id);
            if(maior==0 && (ultimo==0 || fim-ultimo>3*segundo)) return "--";
            return maior.ToString();
        }
    }
    public void Dispose() {
        if(sessao!=0) ControlTraceW(sessao,null,new Propriedades(),1);
        if(leitor!=ulong.MaxValue) CloseTrace(leitor);
    }
}

class SimpleFPS : Form {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,int mod,int tecla);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr modo);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int a,int flags);
    readonly NotifyIcon icone=new NotifyIcon();
    readonly Timer timer=new Timer { Interval=250 };
    Medidor medidor;
    string valor="--";
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle|=0x080800A0; return p; }
    }
    Opcoes op;
    Painel painel;
    bool pronto, encerrando;
    SimpleFPS() {
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        TopMost=true;
        StartPosition=FormStartPosition.Manual;
        ClientSize=new Size(128,36);
        BackColor=TransparencyKey=Color.Magenta;
        DoubleBuffered=true;
        Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        icone.Icon=Icon;
        icone.Text="SimpleFPS • Configurações";
        icone.DoubleClick+=delegate { Configurar(); };
        var menu=new ContextMenuStrip();
        menu.Items.Add("Configurações",null,delegate { Configurar(); });
        menu.Items.Add("Diagnóstico de FPS",null,delegate {
            MessageBox.Show((medidor==null?"Ative o contador para iniciar a medição.":medidor.Diagnostico())+ultimoPrint,"SimpleFPS 2.1.2");
        });
        menu.Items.Add("Sair",null,delegate { Sair(); });
        icone.ContextMenuStrip=menu;
        icone.Visible=true;
        timer.Tick+=delegate { Atualizar(); };
    }
    void Ligar() {
        medidor=new Medidor();
        try { medidor.Iniciar(); }
        catch { Desligar(); throw; }
        Atualizar();
        timer.Start();
    }
    void Desligar() {
        anterior=IntPtr.Zero; processoAtivo=""; desenhar=false;
        timer.Stop();
        if(medidor!=null) medidor.Dispose();
        medidor=null;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Area { public int x,y,d,b; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr janela,out Area area);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr janela,ref Point ponto);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr janela);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Estilo(IntPtr janela,int indice);
    IntPtr anterior;
    int intervalo, pidLido;
    string ultimoPrint="";
    internal static Rectangle AreaContador(Rectangle tela,Rectangle cliente) {
        Rectangle parte=Rectangle.Intersect(tela,cliente);
        return parte.Width>=tela.Width*0.9 && parte.Height>=tela.Height*0.85 ? parte : tela;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int size; public Area tela,trabalho; public int flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr h,ref MonitorInfo info);
    static Rectangle MonitorAtual(IntPtr janela) {
        MonitorInfo m=new MonitorInfo { size=Marshal.SizeOf(typeof(MonitorInfo)) };
        if(GetMonitorInfoW(MonitorFromWindow(janela,2),ref m))
            return Rectangle.FromLTRB(m.tela.x,m.tela.y,m.tela.d,m.tela.b);
        return Screen.FromHandle(janela).Bounds;
    }
    internal static Rectangle Local(Rectangle monitor, Rectangle cliente, bool medindo, int canto,int n) {
        int w=n*30+20,h=n*7+20;
        Rectangle visivel=Rectangle.Intersect(monitor,cliente);
        Rectangle area=medindo && visivel.Width>=w && visivel.Height>=h ? visivel : AreaContador(monitor,cliente);
        return new Rectangle((canto&1)==0?area.Left:area.Right-w,canto<2?area.Top:area.Bottom-h,w,h);
    }
    static readonly HashSet<string> ignorados=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "explorer","dwm","chrome","firefox","brave","msedge","msedgewebview2","opera","vivaldi",
        "Discord","Spotify","vlc","steam","steamwebhelper","EpicGamesLauncher","EADesktop","GalaxyClient",
        "Battle.net","UbisoftConnect","SimpleFPS","ShellExperienceHost","SearchHost","StartMenuExperienceHost",
        "SystemSettings","Taskmgr","WindowsTerminal","Code","Teams","ms-teams","obs64","GameBar"
    };
    internal static bool Candidato(string nome,Rectangle area) {
        return area.Width>=320 && area.Height>=200 && !ignorados.Contains(nome);
    }
    internal sealed class Deteccao {
        int amostras;
        bool jogo;
        public bool Ler(bool mudou,bool candidato,string fps) {
            if(mudou || !candidato || fps=="--") { amostras=0; jogo=false; }
            int n;
            if(!candidato || !int.TryParse(fps,out n)) return false;
            if(n>=8) { if(amostras<3) amostras++; }
            else amostras=0;
            if(amostras>=3) jogo=true;
            return jogo;
        }
    }
    readonly Deteccao detector=new Deteccao();
    bool desenhar;
    string processoAtivo="";
    bool reexibir;
    void Atualizar() {
        IntPtr janela=GetForegroundWindow();
        int pid;
        GetWindowThreadProcessId(janela,out pid);
        Rectangle tela=MonitorAtual(janela);
        Area cliente;
        Point origem=Point.Empty;
        Rectangle alvo=Rectangle.Empty;
        if(janela!=IntPtr.Zero && GetClientRect(janela,out cliente) && ClientToScreen(janela,ref origem))
            alvo=new Rectangle(origem.X,origem.Y,cliente.d,cliente.b);
        bool troca=pid!=pidLido || janela!=anterior;
        if(troca) processoAtivo=op.jogos?Identificar(pid):"";
        bool candidato=!op.jogos || Candidato(processoAtivo,alvo);
        string novo=medidor.Ler(candidato?pid:0);
        bool exibir=!op.jogos || detector.Ler(troca,candidato,novo);
        if(exibir!=desenhar) { desenhar=exibir; Invalidate(); }
        Rectangle pos=Local(tela,alvo,novo!="--",op.canto,op.escala);
        bool mudou=janela!=anterior || reexibir;
        reexibir=false;
        anterior=janela;
        bool conferir=++intervalo>=4;
        if(conferir) intervalo=0;
        bool coberto=conferir && ((Estilo(janela,-20)&8)!=0 || (Estilo(Handle,-20)&8)==0);
        if(mudou || coberto || Bounds!=pos || (Visible && !IsWindowVisible(Handle))) {
            SetWindowPos(Handle,new IntPtr(-1),pos.X,pos.Y,pos.Width,pos.Height,0x10 | (Visible?0x40:0));
            Invalidate();
        }
        pidLido=pid;
        if(novo!=valor) { valor=novo; Invalidate(); }
    }
    // Dígitos de 5 por 7 pixels, ampliados sem suavização.
    static readonly string[] mapa={
        "0E11111111110E","040C040404040E","0E11010204081F","1E01010E01011E",
        "02060A121F0202","1F10101E01011E","0E10101E11110E","1F010204080808",
        "0E11110E11110E","0E11110F01010E","0000000E000000"};
    protected override void OnPaint(PaintEventArgs e) {
        if(op!=null && desenhar) Desenhar(e.Graphics,ClientRectangle,valor,op);
    }
    internal static void Desenhar(Graphics g,Rectangle area,string valor,Opcoes o) {
        int n=o.escala;
        int px=(o.canto&1)==0?10:area.Width-10-(6*valor.Length-1)*n;
        int py=o.canto<2?10:area.Height-10-7*n;
        using(var tinta=new SolidBrush(o.cor))
        for(int b=2;b>=0;b-=2)
        for(int i=0;i<valor.Length;i++) {
            string bits=mapa[valor[i]=='-'?10:valor[i]-'0'];
            for(int y=0;y<7;y++) {
                int linha=Convert.ToInt32(bits.Substring(y*2,2),16);
                for(int x=0;x<5;x++) if((linha & (16>>x))!=0)
                    g.FillRectangle(b==0?(Brush)tinta:(o.cor.GetBrightness()<0.22?Brushes.White:Brushes.Black),px+(6*i+x)*n-b,py+y*n-b,n+2*b,n+2*b);
            }
        }
    }
    readonly AvisoPrint aviso=new AvisoPrint();
    bool salvando;
    internal static string PastaApp(string raiz,string nome) {
        nome=(nome??"").Trim().TrimEnd('.').TrimEnd();
        foreach(char c in Path.GetInvalidFileNameChars()) nome=nome.Replace(c,'_');
        if(nome.Length==0 || nome.Length>100 || nome==".." || nome==".") nome="Outros";
        if(System.Text.RegularExpressions.Regex.IsMatch(nome.Split('.')[0].Trim().ToUpperInvariant(),
            "^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$")) nome="_"+nome;
        string dir=Path.Combine(raiz,nome);
        if(dir.Length>200) return raiz;
        DirectoryInfo info=Directory.CreateDirectory(dir);
        if((info.Attributes & FileAttributes.ReparsePoint)!=0) return raiz;
        return dir;
    }
    static string Identificar(int pid) {
        if(pid>0) try {
            using(var processo=Process.GetProcessById(pid)) return processo.ProcessName;
        } catch(ArgumentException) {} catch(InvalidOperationException) {}
          catch(System.ComponentModel.Win32Exception) {}
        return "Outros";
    }
    void Capturar() {
        if(salvando) return;
        IntPtr janela=GetForegroundWindow();
        int pid;
        GetWindowThreadProcessId(janela,out pid);
        if(janela==IntPtr.Zero || pid<=0 || !IsWindowVisible(janela)) return;
        Rectangle monitor=MonitorAtual(janela),r=monitor;
        if(op.recortar) {
            Area a; Point origem=Point.Empty;
            if(!GetClientRect(janela,out a) || !ClientToScreen(janela,ref origem))
                throw new IOException("Não foi possível localizar a janela para a captura.");
            r=Rectangle.Intersect(monitor,new Rectangle(origem.X,origem.Y,a.d,a.b));
            if(r.Width<=0 || r.Height<=0) throw new IOException("Janela fora da tela.");
        }
        ultimoPrint="\n\nÚltima captura às "+DateTime.Now.ToString("HH:mm:ss")+" • PID "+pid+
            "\nFPS: "+(medidor==null?"desativado":pid==pidLido?valor:"mudança de janela")+
            "\nJanela do contador visível para o Windows: "+(IsWindowVisible(Handle)?"sim":"não")+
            "\nJanela do jogo sempre no topo: "+((Estilo(janela,-20)&8)!=0?"sim":"não");
        aviso.OcultarAntesDaCaptura();
        Bitmap foto=new Bitmap(r.Width,r.Height,PixelFormat.Format24bppRgb);
        try {
            if(GetForegroundWindow()!=janela) { foto.Dispose(); return; }
            using(Graphics g=Graphics.FromImage(foto)) g.CopyFromScreen(r.Location,Point.Empty,r.Size);
            if(GetForegroundWindow()!=janela) { foto.Dispose(); return; }
        } catch { foto.Dispose(); throw; }
        Opcoes captura=op;
        salvando=true;
        var tarefa=new System.ComponentModel.BackgroundWorker();
        tarefa.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs args) {
            using(foto) {
                Opcoes.VerificarPasta(captura.pasta);
                Directory.CreateDirectory(captura.pasta);
                string pasta=captura.separar ? PastaApp(captura.pasta,Identificar(pid)) : captura.pasta;
                Opcoes.VerificarPasta(pasta);
                string nome=DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
                string destino=Path.Combine(pasta,nome+"."+Opcoes.formatos[captura.formato].ToLowerInvariant());
                string tmp=destino+".tmp";
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    try { foto.Save(f,new[]{ImageFormat.Png,ImageFormat.Jpeg,ImageFormat.Bmp}[captura.formato]); }
                    catch { f.Dispose(); File.Delete(tmp); throw; }
                }
                try { File.Move(tmp,destino); args.Result=destino; }
                catch { File.Delete(tmp); throw; }
            }
        };
        tarefa.RunWorkerCompleted+=delegate(object s,System.ComponentModel.RunWorkerCompletedEventArgs e) {
            salvando=false;
            if(e.Error!=null) MessageBox.Show(e.Error.Message,"Falha ao salvar");
            else if(!encerrando) aviso.Mostrar(captura.discreto?Path.GetFileName((string)e.Result):(string)e.Result,monitor,Visible && op.canto==1 ? op.escala*7+20 : 0);
            tarefa.Dispose();
            if(encerrando) Sair();
        };
        tarefa.RunWorkerAsync();
    }
    bool Registrar(int id,Keys k) {
        int mod=0x4000;
        if((k&Keys.Alt)!=0) mod|=1;
        if((k&Keys.Control)!=0) mod|=2;
        if((k&Keys.Shift)!=0) mod|=4;
        return RegisterHotKey(Handle,id,mod,(int)(k&Keys.KeyCode));
    }
    void Liberar() {
        pronto=false;
        UnregisterHotKey(Handle,1);
        UnregisterHotKey(Handle,2);
    }
    void Aplicar(Opcoes nova) {
        Liberar();
        try {
            if(!Registrar(1,nova.fps)) throw new Exception("Atalho ocupado: "+Opcoes.Nome(nova.fps));
            if(!Registrar(2,nova.foto)) throw new Exception("Atalho ocupado: "+Opcoes.Nome(nova.foto));
            if(nova!=op) nova.Salvar();
            op=nova;
            BackColor=TransparencyKey=op.cor.ToArgb()==Color.Magenta.ToArgb()?Color.Cyan:Color.Magenta;
            pronto=true;
            Invalidate();
        } catch { Liberar(); throw; }
    }
    void Configurar() {
        if(encerrando) return;
        if(painel!=null) { painel.WindowState=FormWindowState.Normal; painel.Activate(); return; }
        bool ativo=medidor!=null || op==null;
        string aviso=null;
        if(op==null) {
            try { op=Opcoes.Ler(); }
            catch { op=new Opcoes(); aviso="Opções inválidas. Os padrões foram restaurados."; }
            if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                aviso="O Windows pode exigir execução como administrador para medir FPS. Os prints funcionam sem elevação.";
        }
        Hide(); Desligar(); Liberar();
        using(var janela=new Painel(op,ativo,aviso)) {
            painel=janela;
            painel.Icon=Icon;
            painel.aplicar=Aplicar;
            if(painel.ShowDialog()==DialogResult.OK) ativo=painel.iniciar;
            bool fim=painel.sair;
            painel=null;
            if(fim) { Sair(); return; }
        }
        if(!pronto) {
            try { Aplicar(op); }
            catch(Exception e) { MessageBox.Show(e.Message,"SimpleFPS"); BeginInvoke(new Action(Configurar)); return; }
        }
        if(ativo) Exibir();
    }
    void Exibir() {
        try { Ligar(); Show(); }
        catch(Exception e) {
            Desligar();
            var win=e as System.ComponentModel.Win32Exception;
            string ajuda=win!=null && win.NativeErrorCode==5
                ? "\nSaia pelo ícone perto do relógio e execute como administrador." : "";
            MessageBox.Show("Medição indisponível. "+e.Message+ajuda+"\nOs prints continuam ativos.","SimpleFPS 2.1.2");
        }
    }
    void Sair() {
        if(painel!=null) { painel.sair=true; painel.Close(); return; }
        encerrando=true;
        Liberar(); Desligar(); Hide();
        if(!salvando) Application.ExitThread();
    }
    protected override void WndProc(ref Message m) {
        // Mudança de resolução, DPI ou composição do Windows.
        if(m.Msg==0x7e || m.Msg==0x2e0 || m.Msg==0x31e) reexibir=true;
        if(m.Msg==0x312) {
            if(!pronto || painel!=null) return;
            int id=m.WParam.ToInt32();
            if(id!=1 && id!=2) return;
            Keys tecla=id==1?op.fps:op.foto;
            int mod=((tecla&Keys.Control)!=0?2:0)|((tecla&Keys.Alt)!=0?1:0)|((tecla&Keys.Shift)!=0?4:0);
            if((int)(m.LParam.ToInt64()>>16)!=(int)(tecla&Keys.KeyCode) || (m.LParam.ToInt64()&15)!=mod) return;
            try {
                if(m.WParam.ToInt32()==2) Capturar();
                else if(m.WParam.ToInt32()==1) {
                    if(Visible) { Hide(); Desligar(); }
                    else Exibir();
                }
            } catch(Exception erro) { MessageBox.Show(erro.Message,"SimpleFPS"); }
            return;
        }
        base.WndProc(ref m);
    }
    [STAThread] static void Main() {
        try {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool unica;
            using(var trava=new System.Threading.Mutex(true,"Local\\SimpleFPS.Config.2",out unica)) {
                if(!unica) { MessageBox.Show("Abra Configurações pelo ícone perto do relógio.","SimpleFPS já está aberto"); return; }
                using(var app=new SimpleFPS()) {
                    IntPtr h=app.Handle;
                    try {
                        app.BeginInvoke(new Action(app.Configurar));
                        Application.Run();
                    } finally {
                        app.Desligar();
                        app.aviso.Dispose();
                        app.icone.Dispose();
                        app.timer.Dispose();
                    }
                }
            }
        } catch(Exception erro) { MessageBox.Show(erro.Message,"SimpleFPS"); }
    }
}

sealed class AvisoPrint : Form {
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    readonly Timer tempo=new Timer { Interval=4000 };
    readonly Font titulo=new Font("Segoe UI",10,FontStyle.Bold);
    readonly Font texto=new Font("Segoe UI",9);
    const TextFormatFlags estilo=TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
        TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;
    string caminho="";
    int margem, altura;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle|=0x080800A0; return p; }
    }
    public AvisoPrint() {
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        ShowInTaskbar=false;
        TopMost=true;
        BackColor=Color.FromArgb(21,24,31);
        Opacity=0.96;
        DoubleBuffered=true;
        tempo.Tick+=delegate { tempo.Stop(); Hide(); };
    }
    public void OcultarAntesDaCaptura() {
        if(!Visible) return;
        tempo.Stop();
        Hide();
        DwmFlush();
    }
    public void Mostrar(string arquivo,Rectangle tela,int recuo) {
        caminho=arquivo;
        margem=Math.Max(12,texto.Height);
        int largura=Math.Min(tela.Width-4*margem,30*margem);
        altura=titulo.Height+6;
        Size tamanho=TextRenderer.MeasureText(caminho,texto,new Size(largura,int.MaxValue),estilo);
        int w=Math.Min(largura,Math.Max(13*margem,tamanho.Width+4))+2*margem;
        Bounds=new Rectangle(tela.Right-w-margem,tela.Top+recuo+margem,w,2*margem+altura+tamanho.Height+2);
        Invalidate();
        Show();
        tempo.Start();
    }
    protected override void OnPaint(PaintEventArgs e) {
        TextRenderer.DrawText(e.Graphics,"Print salvo",titulo,new Point(margem,margem),Color.FromArgb(255,225,15),TextFormatFlags.NoPadding);
        TextRenderer.DrawText(e.Graphics,caminho,texto,new Rectangle(margem,margem+altura,
            Width-2*margem,Height-2*margem-altura),Color.White,estilo);
    }
    protected override void Dispose(bool disposing) {
        if(disposing) { tempo.Dispose(); titulo.Dispose(); texto.Dispose(); }
        base.Dispose(disposing);
    }
}

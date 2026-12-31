using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

class Opcoes {
    public bool separar=true, jogos=true, recortar=true, discreto=true;
    public string pasta=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"SimpleFPS");
    public int formato=0, escala=4, canto=0;
    public Color cor=Color.Yellow;
    public Keys fps=Keys.F9, foto=Keys.F10;
    public static readonly string[] formatos={"PNG","JPG","BMP"};
    static readonly string arquivo=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SimpleFPS","opcoes.txt");
    public static string Nome(Keys k) { return new KeysConverter().ConvertToString(k); }
    public static bool Aceita(Keys k) {
        int n=(int)(k&Keys.KeyCode);
        return (k & ~(Keys.KeyCode|Keys.Shift|Keys.Alt|Keys.Control))==0 &&
            ((n>=112 && n<=122) || ((k&(Keys.Control|Keys.Alt))!=0 &&
            ((n>=65 && n<=90) || (n>=48 && n<=57))));
    }
    public void Validar() {
        if(!Aceita(fps)||!Aceita(foto)||fps==foto) throw new Exception("Escolha dois atalhos diferentes.");
        if(escala<2||escala>8||canto<0||canto>3||formato<0||formato>=formatos.Length)
            throw new Exception("Configuração inválida.");
        if(pasta.Length<3 || !char.IsLetter(pasta[0]) || pasta[1]!=':' || pasta[2]!='\\' ||
            pasta.IndexOf(':',2)>=0 || pasta.IndexOfAny(Path.GetInvalidPathChars())>=0)
            throw new Exception("Escolha uma pasta em uma unidade do computador.");
        pasta=Path.GetFullPath(pasta);
    }
    public static Opcoes Ler() {
        string origem=File.Exists(arquivo)?arquivo:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FPSLeve","opcoes.txt");
        if(!File.Exists(origem)) return new Opcoes();
        if(new FileInfo(origem).Length>8192) throw new Exception();
        string[] v=File.ReadAllLines(origem);
        var o=new Opcoes {pasta=v[0],formato=int.Parse(v[1]),escala=int.Parse(v[2]),canto=int.Parse(v[3]),
            cor=Color.FromArgb(int.Parse(v[4]) | unchecked((int)0xff000000)),fps=(Keys)int.Parse(v[5]),foto=(Keys)int.Parse(v[6])};
        o.separar=v.Length<8 || bool.Parse(v[7]);
        if(v.Length>=12 && v[8]=="priv1") {
            o.jogos=bool.Parse(v[9]); o.recortar=bool.Parse(v[10]); o.discreto=bool.Parse(v[11]);
        }
        o.Validar();
        return o;
    }
    public static void VerificarPasta(string destino) {
        var d=new DirectoryInfo(destino);
        DriveType tipo=new DriveInfo(d.Root.FullName).DriveType;
        if(tipo!=DriveType.Fixed && tipo!=DriveType.Removable && tipo!=DriveType.Ram)
            throw new IOException("Escolha uma unidade local.");
        for(;d!=null;d=d.Parent)
            if(d.Exists && (d.Attributes & FileAttributes.ReparsePoint)!=0)
                throw new IOException("Escolha uma pasta local sem links ou redirecionamentos.");
    }
    public void Salvar() {
        Validar();
        VerificarPasta(pasta);
        VerificarPasta(Path.GetDirectoryName(arquivo));
        Directory.CreateDirectory(pasta);
        // Verifica a permissão antes de substituir as preferências.
        using(new FileStream(Path.Combine(pasta,"SimpleFPS-"+Guid.NewGuid().ToString("N")+".tmp"),
            FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose)) {}
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo));
        string tmp=arquivo+Guid.NewGuid().ToString("N");
        try {
            using(var w=new StreamWriter(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))) {
                w.WriteLine(pasta); w.WriteLine(formato); w.WriteLine(escala); w.WriteLine(canto);
                w.WriteLine(cor.ToArgb()); w.WriteLine((int)fps); w.WriteLine((int)foto);
                w.WriteLine(separar);
                w.WriteLine("priv1"); w.WriteLine(jogos); w.WriteLine(recortar); w.WriteLine(discreto);
            }
            if(File.Exists(arquivo)) File.Replace(tmp,arquivo,null);
            else File.Move(tmp,arquivo);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
}
class Painel : Form {
    readonly Color tinta=Color.FromArgb(26,34,47), verde=Color.FromArgb(0,104,88);
    Opcoes o;
    Panel previa;
    Button cor;
    TextBox pasta;
    ComboBox formato,tamanho,lugar;
    TextBox fps,foto;
    public bool sair;
    public bool iniciar;
    public Action<Opcoes> aplicar;
    T Campo<T>(T c,int x,int y,int w,int h) where T:Control {
        c.SetBounds(x,y,w,h);
        Controls.Add(c);
        return c;
    }
    void Texto(string t,int x,int y,int w,bool forte=false) {
        Campo(new Label { Text=t,Font=new Font(Font,forte?FontStyle.Bold:FontStyle.Regular),
            ForeColor=forte?verde:tinta,AutoEllipsis=true },x,y,w,24);
    }
    Button Botao(string t,int x,int y,int w,bool destaque=false) {
        var b=Campo(new Button { Text=t,FlatStyle=FlatStyle.Flat,BackColor=destaque?verde:Color.White,
            ForeColor=destaque?Color.White:tinta,Cursor=Cursors.Hand },x,y,w,34);
        b.FlatAppearance.BorderColor=destaque?verde:Color.FromArgb(205,213,220);
        return b;
    }
    ComboBox Lista(string[] itens,int i,int x,int y,int w) {
        var c=Campo(new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList },x,y,w,30);
        c.Items.AddRange(itens); c.SelectedIndex=i;
        return c;
    }
    TextBox Tecla(Keys k,int x) {
        var c=Campo(new TextBox {ReadOnly=true,BackColor=Color.White,Text=Opcoes.Nome(k),Tag=k,
            TextAlign=HorizontalAlignment.Center},x,431,210,30);
        c.Enter+=delegate { c.SelectAll(); };
        c.KeyDown+=delegate(object s,KeyEventArgs e) {
            if(e.KeyCode==Keys.Tab || e.KeyCode==Keys.Escape) return;
            e.SuppressKeyPress=true;
            if(Opcoes.Aceita(e.KeyData)) { c.Tag=e.KeyData; c.Text=Opcoes.Nome(e.KeyData); }
        };
        return c;
    }
    void Pintar() {
        cor.BackColor=o.cor;
        cor.ForeColor=o.cor.GetBrightness()<0.52?Color.White:Color.Black;
        cor.Text="#"+(o.cor.ToArgb()&0xffffff).ToString("X6");
        previa.Invalidate();
    }
    public Painel(Opcoes atual,bool ativo,string aviso) {
        o=new Opcoes {cor=atual.cor,escala=atual.escala,canto=atual.canto};
        iniciar=ativo;
        Text="SimpleFPS 2.1.2";
        Font=new Font("Segoe UI",10);
        BackColor=Color.FromArgb(247,249,250);
        ForeColor=tinta;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        SuspendLayout();
        ClientSize=new Size(484,682);
        AutoScroll=true;
        Campo(new Label {Text="SimpleFPS",Font=new Font(Font.FontFamily,17,FontStyle.Bold)},24,14,210,38);
        var ligar=Campo(new CheckBox {Text="Exibir contador",Checked=ativo,AutoSize=true},318,24,142,26);
        Texto("CONTADOR",24,67,210,true);
        previa=Campo(new Panel {BackColor=tinta},24,98,210,119);
        previa.Paint+=delegate(object s,PaintEventArgs e) {
            SimpleFPS.Desenhar(e.Graphics,previa.ClientRectangle,"144",o);
        };
        Texto("Tamanho",250,69,96); Texto("Cor",359,69,90);
        tamanho=Lista(new[]{"14 px","21 px","28 px","35 px","42 px","49 px","56 px"},o.escala-2,250,98,96);
        cor=Botao("",358,94,102);
        Texto("Posição",250,148,200);
        lugar=Lista(new[]{"Superior esquerdo","Superior direito","Inferior esquerdo","Inferior direito"},o.canto,250,177,210);
        tamanho.SelectedIndexChanged+=delegate { o.escala=tamanho.SelectedIndex+2; Pintar(); };
        lugar.SelectedIndexChanged+=delegate { o.canto=lugar.SelectedIndex; Pintar(); };
        cor.Click+=delegate {
            using(var d=new ColorDialog {Color=o.cor,FullOpen=true})
                if(d.ShowDialog(this)==DialogResult.OK) { o.cor=d.Color; Pintar(); }
        };
        Pintar();
        Texto("CAPTURAS",24,245,210,true);
        Texto("Pasta de destino",24,276,280);
        Texto("Formato",358,276,104);
        pasta=Campo(new TextBox {Text=atual.pasta},24,302,266,30);
        var buscar=Botao("...",296,298,48);
        buscar.AccessibleName="Escolher pasta";
        buscar.Click+=delegate {
            using(var d=new FolderBrowserDialog {SelectedPath=pasta.Text,Description="Salvar capturas em"})
                if(d.ShowDialog(this)==DialogResult.OK) pasta.Text=d.SelectedPath;
        };
        formato=Lista(Opcoes.formatos,atual.formato,358,302,102);
        var separar=Campo(new CheckBox {Text="Criar subpasta por jogo ou aplicativo",Checked=atual.separar,AutoSize=true},24,337,435,24);
        Texto("ATALHOS",24,370,200,true);
        Texto("Mostrar ou ocultar FPS",24,403,218);
        Texto("Tirar print",250,403,206);
        fps=Tecla(atual.fps,24); foto=Tecla(atual.foto,250);
        Campo(new Label {Text=aviso??"Clique no campo e pressione F1 a F11 ou Ctrl/Alt + letra ou número.",
            ForeColor=aviso==null?Color.DimGray:Color.Maroon},24,466,436,55);
        var jogos=Campo(new CheckBox {Text="Exibir FPS só em jogos detectados",Checked=atual.jogos,AutoSize=true},24,522,436,24);
        var recorte=Campo(new CheckBox {Text="Capturar só a área visível da janela ativa",Checked=atual.recortar,AutoSize=true},24,551,436,24);
        var privado=Campo(new CheckBox {Text="Ocultar a pasta no aviso de captura",Checked=atual.discreto,AutoSize=true},24,580,436,24);
        var fim=Botao("Sair do app",24,624,121);
        fim.Click+=delegate { sair=true; Close(); };
        var ok=Botao("Salvar e minimizar",265,624,195,true);
        ok.Click+=delegate {
            try {
                o.separar=separar.Checked; o.jogos=jogos.Checked; o.recortar=recorte.Checked; o.discreto=privado.Checked;
                o.pasta=pasta.Text.Trim(); o.formato=formato.SelectedIndex;
                o.fps=(Keys)fps.Tag; o.foto=(Keys)foto.Tag;
                o.Validar(); aplicar(o);
                iniciar=ligar.Checked;
                DialogResult=DialogResult.OK;
            } catch(Exception ex) { MessageBox.Show(this,ex.Message,"Confira as opções"); }
        };
        AcceptButton=ok;
        ResumeLayout(true);
    }
}

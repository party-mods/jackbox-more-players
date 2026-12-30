using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Jackbox: more players installer")]
[assembly: AssemblyDescription("Unofficial fan mod")]
[assembly: AssemblyVersion("1.0.0.0")]

class Game { public string Id, Name, Pack, From, To, NotePt = "", NoteEn = "", Dir = ""; }
class Item { public string Rel, Old, New, Delta; public int Size; }
enum St { Missing, Ready, Installed, Unknown }

// Every game file is rebuilt from the player's own copy plus a small list of differences. The originals are kept in a backup folder.
static class Core
{
    const string Backup = "_more_players_backup";
    public static bool Pt = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt";
    public static string L(string pt, string en) { return Pt ? pt : en; }
    public static readonly Game[] Games = {
        new Game { Id = "Quiplash3", Name = "Quiplash 3", Pack = "The Jackbox Party Starter", From = "8", To = "12" },
        new Game { Id = "triviadeath2", Name = "Trivia Murder Party 2", Pack = "The Jackbox Party Starter", From = "8", To = "10" },
        new Game { Id = "TriviaRPG", Name = "Legends of Trivia", Pack = "The Jackbox Party Pack 11", From = "6", To = "8", NotePt = "+ Campanha Completa", NoteEn = "+ The Full Quest" } };
    static readonly List<Item>[] Items = Load();
    static byte[] Entry(string n)
    {
        using (var z = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("mod.zip"), ZipArchiveMode.Read))
        using (var s = z.GetEntry(n).Open()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
    }
    static List<Item>[] Load()
    {
        var r = Games.Select(g => new List<Item>()).ToArray();
        foreach (var l in Encoding.UTF8.GetString(Entry("list.txt")).Split('\n'))
        {
            var p = l.Trim().Split('|'); if (p.Length < 6) continue;
            r[Array.FindIndex(Games, g => g.Id == p[0])].Add(new Item { Rel = p[1], Old = p[2], New = p[3], Delta = p[4], Size = int.Parse(p[5]) });
        }
        return r;
    }
    static List<Item> Of(Game g) { return Items[Array.IndexOf(Games, g)]; }
    static string At(string d, string p) { return Path.Combine(d, p.Replace('/', Path.DirectorySeparatorChar)); }
    static string Hash(byte[] b) { using (var s = SHA1.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
    static byte[] Body(string f)
    {
        var b = File.ReadAllBytes(f);
        if (b.Length < 10 || b[0] != 'C' || b[1] != 'W' || b[2] != 'S') return b;
        var o = new MemoryStream(BitConverter.ToInt32(b, 4)); o.WriteByte((byte)'F'); o.Write(b, 1, 7);
        using (var d = new DeflateStream(new MemoryStream(b, 10, b.Length - 10), CompressionMode.Decompress)) d.CopyTo(o);
        return o.ToArray();
    }
    static void Save(string f, byte[] b, bool pack)
    {
        string t = f + ".tmp";
        using (var o = File.Create(t))
        {
            if (!pack) o.Write(b, 0, b.Length);
            else
            {
                o.WriteByte((byte)'C'); o.Write(b, 1, 7); o.WriteByte(0x78); o.WriteByte(0x9C);
                using (var d = new DeflateStream(o, CompressionMode.Compress, true)) d.Write(b, 8, b.Length - 8);
                uint x = 1, y = 0; for (int i = 8; i < b.Length; i++) { x += b[i]; if (x >= 65521) x -= 65521; y += x; if (y >= 65521) y -= 65521; }
                uint a = y << 16 | x; o.Write(new[] { (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a }, 0, 4);
            }
        }
        if (File.Exists(f)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
        File.Move(t, f);
    }
    static byte[] Patch(byte[] a, byte[] p, int size)
    {
        var o = new byte[size]; int i = 0, n = 0;
        Func<int> v = () => { int r = 0, s = 0; while (true) { int c = p[i++]; r |= (c & 127) << s; if (c < 128) return r; s += 7; } };
        while (i < p.Length) { int k = v(); Buffer.BlockCopy(p, i, o, n, k); i += k; n += k; int c = v(), f = v(); Buffer.BlockCopy(a, f, o, n, c); n += c; }
        return o;
    }
    static bool Has(Game g, string p) { return p != "" && Directory.Exists(Path.Combine(p, "games", g.Id)); }
    public static string Find(Game g)
    {
        var l = new List<string>();
        foreach (var k in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath" })
            try { var q = k.Split('|'); var v = Microsoft.Win32.Registry.GetValue(q[0], q[1], null) as string; if (v != null) l.Add(v.Replace('/', '\\')); } catch (Exception) { }
        l.Add(@"C:\Program Files (x86)\Steam");
        foreach (var s in l.ToArray())
            try { string vdf = Path.Combine(s, "steamapps", "libraryfolders.vdf"); if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) l.Add(m.Groups[1].Value.Replace(@"\\", @"\")); }
            catch (Exception) { }
        foreach (var s in l) { string p = Path.Combine(s, "steamapps", "common", g.Pack); if (Has(g, p)) return p; }
        return "";
    }
    static string BackupDir(Game g) { return Path.Combine(g.Dir, Backup, g.Id); }
    static string FileOf(Game g, string rel) { return At(Path.Combine(g.Dir, "games", g.Id), rel); }
    // what this mod wrote last time, so that a newer version can update an older one
    static Dictionary<string, string> Written(Game g)
    {
        var d = new Dictionary<string, string>(); string f = Path.Combine(BackupDir(g), "installed.txt");
        if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) { var p = l.Split('|'); if (p.Length == 2) d[p[0]] = p[1]; }
        return d;
    }
    static bool Older(Game g, Dictionary<string, string> w, string rel, string h) { return w.ContainsKey(rel) && w[rel] == h && File.Exists(At(BackupDir(g), rel)); }
    public static St State(Game g)
    {
        if (!Has(g, g.Dir)) return St.Missing;
        bool all = true; var w = Written(g);
        foreach (var r in Of(g).GroupBy(x => x.Rel))
        {
            string f = FileOf(g, r.Key); if (!File.Exists(f)) return St.Unknown;
            string h = Hash(Body(f)); if (r.Any(x => x.New == h)) continue;
            all = false; if (r.Any(x => x.Old == h)) continue;
            if (!Older(g, w, r.Key, h) || !r.Any(x => x.Old == Hash(Body(At(BackupDir(g), r.Key))))) return St.Unknown;
        }
        return all ? St.Installed : St.Ready;
    }
    // the player range shown in the pack's own menu
    static void Menu(Game g, string max)
    {
        try
        {
            string f = At(g.Dir, "games/Picker/content.json"); if (!File.Exists(f)) return; string s = File.ReadAllText(f);
            string n = Regex.Replace(s, @"(""name"":\s*""" + g.Id + @"""[^\]]*?""PLAYERS"",\s*""value"":\s*""\d+-)\d+", m => m.Groups[1].Value + max);
            if (n != s) { File.SetAttributes(f, FileAttributes.Normal); File.WriteAllText(f, n, new UTF8Encoding(false)); }
        }
        catch (IOException) { }
    }
    static void Closed(Game g) { if (Process.GetProcessesByName(g.Pack).Length > 0) throw new Exception(L("O jogo está aberto. Feche e tente de novo: ", "The game is running. Close it and try again: ") + g.Pack); }
    public static void Install(Game g)
    {
        Closed(g); var todo = new List<Action>(); var undo = new List<Action>(); var w = Written(g);
        // nothing is written until every file of this game was checked and rebuilt
        foreach (var r in Of(g).GroupBy(x => x.Rel))
        {
            string rel = r.Key, f = FileOf(g, rel), k = At(BackupDir(g), rel); var a = Body(f); string h = Hash(a);
            if (r.Any(x => x.New == h)) { w[rel] = h; continue; }
            bool old = !r.Any(x => x.Old == h) && Older(g, w, rel, h); if (old) { a = Body(k); h = Hash(a); }
            var it = r.FirstOrDefault(x => x.Old == h); if (it == null) throw new Exception(L("Versão desconhecida de ", "Unknown version of ") + rel);
            var b = Patch(a, Entry(it.Delta), it.Size); if (Hash(b) != it.New) throw new Exception(L("Falha ao montar ", "Could not build ") + rel);
            w[rel] = it.New;
            todo.Add(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(k)); if (File.Exists(k)) File.SetAttributes(k, FileAttributes.Normal);
                if (!old) File.Copy(f, k, true); undo.Add(() => File.Copy(k, f, true)); Save(f, b, rel.EndsWith(".swf"));
            });
        }
        try { foreach (var t in todo) t(); }
        catch (Exception) { foreach (var u in undo) try { u(); } catch (Exception) { } throw; }
        if (todo.Count > 0 || Directory.Exists(BackupDir(g))) File.WriteAllLines(Path.Combine(BackupDir(g), "installed.txt"), w.Select(x => x.Key + "|" + x.Value).ToArray());
        Menu(g, g.To);
    }
    public static bool Remove(Game g)
    {
        if (!Has(g, g.Dir) || !Directory.Exists(BackupDir(g))) return false;
        Closed(g); var w = Written(g);
        foreach (var r in Of(g).GroupBy(x => x.Rel))
        {
            string f = FileOf(g, r.Key), k = At(BackupDir(g), r.Key); if (!File.Exists(k)) continue;
            // a file that Steam or another mod replaced since then is left alone
            bool there = File.Exists(f);
            if (!there || r.Any(x => x.New == Hash(Body(f))) || Older(g, w, r.Key, Hash(Body(f)))) { if (there) File.SetAttributes(f, FileAttributes.Normal); File.Copy(k, f, true); }
            File.SetAttributes(k, FileAttributes.Normal);
        }
        Directory.Delete(BackupDir(g), true); string p = Path.Combine(g.Dir, Backup); if (Directory.GetFileSystemEntries(p).Length == 0) Directory.Delete(p);
        Menu(g, g.From); return true;
    }
}
class Window : Form
{
    readonly CheckBox[] pick; readonly Label[] info; readonly St[] st; readonly Label state = new Label(); readonly Button put = new Button(), take = new Button(), browse = new Button();
    static readonly Color Main = Color.FromArgb(104, 58, 183);
    public Window()
    {
        int n = Core.Games.Length; pick = new CheckBox[n]; info = new Label[n]; st = new St[n];
        Text = Core.L("Jackbox: mais jogadores", "Jackbox: more players"); ClientSize = new Size(620, 420); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(248, 246, 253); ForeColor = Color.FromArgb(38, 30, 66);
        Controls.Add(new Label { Text = Text, Font = new Font("Segoe UI", 20, FontStyle.Bold), ForeColor = Main, Location = new Point(18, 12), AutoSize = true });
        Controls.Add(new Label { Text = Core.L("Mod de fã, não oficial. Aumenta o limite de jogadores nos jogos que você tiver.\nFunciona em todos os idiomas do jogo e com a tradução PT-BR do Party Pack 11.", "Unofficial fan mod. Raises the player limit in the games you own.\nWorks in every language of the game and with the PT-BR translation of Party Pack 11."), Location = new Point(22, 56), Size = new Size(580, 44) });
        for (int i = 0; i < n; i++)
        {
            var g = Core.Games[i]; int y = 112 + i * 58;
            pick[i] = new CheckBox { Location = new Point(26, y), Size = new Size(580, 26), Font = new Font("Segoe UI", 12, FontStyle.Bold), Text = g.Name + ":  " + g.From + " → " + g.To + Core.L(" jogadores ", " players ") + Core.L(g.NotePt, g.NoteEn), Enabled = false };
            info[i] = new Label { Location = new Point(44, y + 27), Size = new Size(560, 22), ForeColor = Color.FromArgb(110, 104, 130), Text = Core.L("Verificando...", "Checking...") };
            Controls.Add(pick[i]); Controls.Add(info[i]);
        }
        put.SetBounds(24, 300, 250, 44); put.Text = Core.L("Instalar", "Install"); put.BackColor = Main; put.ForeColor = Color.White; put.FlatStyle = FlatStyle.Flat; put.Font = new Font("Segoe UI", 12, FontStyle.Bold); put.Click += delegate { Go(true); };
        take.SetBounds(284, 300, 150, 44); take.Text = Core.L("Desfazer", "Undo"); take.FlatStyle = FlatStyle.Flat; take.Click += delegate { Go(false); };
        browse.SetBounds(444, 300, 152, 44); browse.Text = Core.L("Procurar pasta", "Find folder"); browse.FlatStyle = FlatStyle.Flat; browse.Click += delegate { Browse(); };
        state.SetBounds(24, 356, 572, 54); Controls.AddRange(new Control[] { put, take, browse, state });
        Shown += delegate { Updater.Start(this, "jackbox-more-players", "JackboxMorePlayers-Installer.exe", Core.Pt, () => browse.Enabled, m => { if (m != null) put.Enabled = take.Enabled = browse.Enabled = false; else Work(() => { }, null); state.Text = m ?? ""; }); };
        Shown += delegate { Work(() => { foreach (var g in Core.Games) g.Dir = Core.Find(g); }, null); };
    }
    void Browse()
    {
        string p;
        using (var f = new FolderBrowserDialog { Description = Core.L("Escolha a pasta do jogo (Party Starter ou Party Pack 11)", "Choose the game folder (Party Starter or Party Pack 11)") }) { if (f.ShowDialog(this) != DialogResult.OK) return; p = f.SelectedPath; }
        Work(() =>
        {
            bool any = false; foreach (var g in Core.Games) if (Directory.Exists(Path.Combine(p, "games", g.Id))) { g.Dir = p; any = true; }
            if (!any) throw new Exception(Core.L("Não achei nenhum dos jogos nessa pasta.", "None of the games was found in that folder."));
        }, null);
    }
    void Go(bool on)
    {
        var l = Core.Games.Where((g, i) => pick[i].Checked && (on ? st[i] == St.Ready : st[i] != St.Missing)).ToArray();
        if (l.Length == 0) { state.Text = Core.L("Marque pelo menos um jogo.", "Tick at least one game."); return; }
        Work(() =>
        {
            int k = 0;
            foreach (var g in l) { string t = (on ? Core.L("Instalando: ", "Installing: ") : Core.L("Desfazendo: ", "Undoing: ")) + g.Name; BeginInvoke((Action)(() => state.Text = t)); if (on) { Core.Install(g); k++; } else if (Core.Remove(g)) k++; }
            if (k == 0) throw new Exception(Core.L("Não há nada para desfazer.", "There is nothing to undo."));
        }, on ? Core.L("Pronto! Abra o jogo normalmente pela Steam.", "Done! Start the game from Steam as usual.") : Core.L("Pronto! Os arquivos originais voltaram.", "Done! The original files are back."));
    }
    void Work(Action a, string ok)
    {
        put.Enabled = take.Enabled = browse.Enabled = false;
        var th = new Thread(delegate ()
        {
            string err = null;
            try { a(); }
            catch (UnauthorizedAccessException) { err = Core.L("O Windows não deixou gravar na pasta do jogo. Clique com o botão direito no instalador e escolha \"Executar como administrador\".", "Windows did not allow writing to the game folder. Right-click the installer and choose \"Run as administrator\"."); }
            catch (Exception e) { err = e.Message; }
            for (int i = 0; i < st.Length; i++) try { st[i] = Core.State(Core.Games[i]); } catch (Exception) { st[i] = St.Unknown; }
            BeginInvoke((Action)(() =>
            {
                for (int i = 0; i < st.Length; i++)
                {
                    var g = Core.Games[i]; pick[i].Enabled = st[i] != St.Missing; pick[i].Checked = st[i] == St.Ready || st[i] == St.Installed;
                    info[i].Text = g.Pack + ": " + (st[i] == St.Missing ? Core.L("não encontrado neste computador", "not found on this computer") : st[i] == St.Ready ? Core.L("encontrado, pronto para instalar", "found, ready to install") : st[i] == St.Installed ? Core.L("mod instalado", "mod installed") : Core.L("versão diferente, não será alterado", "different version, will not be changed"));
                }
                put.Enabled = st.Contains(St.Ready); take.Enabled = st.Any(s => s == St.Installed || s == St.Unknown); browse.Enabled = true;
                state.Text = err != null ? Core.L("Não deu certo.", "It did not work.") : ok ?? (st.All(s => s == St.Missing) ? Core.L("Não achei os jogos sozinho: clique em Procurar pasta.", "Could not find the games: click Find folder.") : "");
                if (err != null) MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }));
        });
        th.IsBackground = true; th.Start();
    }
}
static class Start
{
    [STAThread]
    static int Main(string[] a)
    {
        if (a.Length == 2 && a[0].StartsWith("/"))
        {
            int bad = 0;
            foreach (var g in Core.Games)
            {
                g.Dir = a[1]; var s = Core.State(g); Console.WriteLine(g.Id + " " + s); if (s == St.Missing) continue;
                try { if (a[0] == "/install" && s == St.Ready) Core.Install(g); if (a[0] == "/uninstall") Core.Remove(g); Console.WriteLine("  -> " + Core.State(g)); } catch (Exception e) { bad = 1; Console.WriteLine("  " + e.Message); }
            }
            return bad;
        }
        try { Application.EnableVisualStyles(); Application.Run(new Window()); return 0; }
        catch (Exception e) { MessageBox.Show(e.ToString(), "Jackbox: more players", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }
}

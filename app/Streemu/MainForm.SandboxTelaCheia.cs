using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Streemu.Ui.Web;

namespace Streemu;

// Prova de tela cheia do sandbox de dev (spec 056). Cobre um monitor DE VERDADE: só com -PermitirTelaCheia e com a pessoa avisada. Tudo num comando só, para a saída estar garantida
// (finally e um vigia de 10 s) mesmo que o script morra no meio; não cobre jogo nem app em tela cheia, e devolve o foco a quem o tinha.
public sealed partial class MainForm
{
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint de, uint para, bool ligar);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder nome, int max);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    static void SandboxTrazer(IntPtr h)
    {
        if (h == IntPtr.Zero) return;
        uint outra = Util.Native.GetWindowThreadProcessId(GetForegroundWindow(), out _), eu = GetCurrentThreadId();
        bool ligada = outra != 0 && outra != eu && AttachThreadInput(eu, outra, true);
        SetForegroundWindow(h);
        if (ligada) AttachThreadInput(eu, outra, false);
    }

    /// <summary>A janela da frente cobre um monitor inteiro (jogo, vídeo, apresentação)? A área de trabalho não conta.</summary>
    static bool SandboxTelaOcupada()
    {
        var h = GetForegroundWindow();
        var classe = new System.Text.StringBuilder(64);
        GetClassName(h, classe, classe.Capacity);
        if (h == IntPtr.Zero || classe.ToString() is "Progman" or "WorkerW" || !GetWindowRect(h, out var r)) return false;
        var tela = Screen.FromHandle(h).Bounds;
        return r.Left <= tela.Left && r.Top <= tela.Top && r.Left + r.Width >= tela.Right && r.Top + r.Height >= tela.Bottom;
    }

    /// <summary>Fundo magenta logo atrás da janela durante a medida: canto arredondado deixa o fundo aparecer, o que a tarja preta do vídeo não disfarça. Não toma o foco.</summary>
    sealed class FundoDaProvaForm : Form
    {
        public FundoDaProvaForm(Rectangle monitor)
        {
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
            Bounds = monitor; BackColor = Color.Magenta;
        }
        protected override bool ShowWithoutActivation => true;
    }

    /// <summary>Lê da TELA os cantos de baixo do monitor (o PrintWindow não serve: pode trazer o arredondamento que a tela não mostra).</summary>
    async Task<(bool Esquerdo, bool Direito)> CantosRetosAsync(Rectangle monitor)
    {
        using var fundo = new FundoDaProvaForm(monitor);
        fundo.Show();
        Util.Native.SetWindowPos(fundo.Handle, Handle, 0, 0, 0, 0, 0x13); // atrás desta janela: NOSIZE | NOMOVE | NOACTIVATE
        await Task.Delay(300);
        bool Reto(int x)
        {
            using var bmp = new Bitmap(1, 1);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(x, monitor.Bottom - 1, 0, 0, bmp.Size);
            var c = bmp.GetPixel(0, 0);
            return !(c.R > 60 && c.B > 60 && c.G < c.R / 2 && c.G < c.B / 2); // magenta, mesmo escurecido pela sombra
        }
        return (Reto(monitor.Left), Reto(monitor.Right - 1));
    }

    async Task<JsonObject> SandboxTelaCheiaAsync(string dono, string foto)
    {
        if (PalcoDaCasca is not { } palco) return new JsonObject { ["erro"] = "sem palco da casca" };
        LiveNoApp? Live() => PalcoSituacao().FirstOrDefault(l => string.Equals(l.Nome, dono, StringComparison.OrdinalIgnoreCase));
        if (Live() is not { } antes) return new JsonObject { ["erro"] = $"'{dono}' nao esta no palco" };
        if (SandboxTelaOcupada()) return new JsonObject { ["erro"] = "ocupado: a janela da frente esta em tela cheia; tente depois" };
        if (SandboxViewerDe(antes.Nome) is not { } v) return new JsonObject { ["erro"] = "sem player" };

        var frente = GetForegroundWindow();
        Rectangle janelaAntes = Bounds, pecaAntes = antes.NaTela;
        var estadoAntes = WindowState;
        var pidAntes = SandboxPidDoPlayer(v);
        var faixaDe = typeof(PalcoWeb).GetField("_faixaCheia", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        bool Faixa() => faixaDe.GetValue(palco) is FaixaDoPalco { IsDisposed: false, Visible: true, Querida: true };
        var r = new JsonObject { ["hospedado"] = v.Hospedado };
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        // vigia: passados 26 s sai da tela cheia mesmo que um passo abaixo esteja preso num await
        using var vigia = new System.Windows.Forms.Timer { Interval = 26000 };
        vigia.Tick += (_, _) => { vigia.Stop(); if (_fullscreenStage) { r["vigia_tirou"] = true; ToggleFullscreen(); } };
        try
        {
            SandboxTrazer(Handle);
            vigia.Start();
            var peca = v.Hospedado ? palco.Host.Peca(antes.Id) : IntPtr.Zero;
            var meio = new Point(pecaAntes.Width / 2, pecaAntes.Height / 2);
            void Post(uint msg, int w, Point p) => Util.Native.PostMessage(peca, msg, (IntPtr)w, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF)));
            if (peca != IntPtr.Zero) { Post(0x201, 1, meio); Post(0x202, 0, meio); Post(0x203, 1, meio); Post(0x202, 0, meio); r["como_abriu"] = "duplo clique na peca"; }
            else { PalcoTelaCheia(antes.Id); r["como_abriu"] = "botao (janela do ffplay nao e uma peca)"; }
            await Task.Delay(1800);
            var tela = Screen.FromControl(this).Bounds;
            var cheia = Live()!;
            r["abriu"] = _fullscreenStage && cheia.TelaCheia;
            r["pid_mantido"] = SandboxPidDoPlayer(v) == pidAntes;
            r["monitor"] = Ret(tela); r["janela"] = Ret(Bounds); r["video"] = Ret(cheia.NaTela);
            r["janela_cobre_o_monitor"] = Bounds.Contains(tela);
            var video = cheia.NaTela;
            r["video_ocupa_o_monitor"] = video.Width >= tela.Width - 4 || video.Height >= tela.Height - 4;
            var lida = SandboxLerLive(v, cheia);
            r["cor"] = lida.Cor; r["quadro"] = lida.Quadro;

            var centro = new Point(video.Width / 2, video.Height / 2);
            if (peca != IntPtr.Zero) { Post(0x200, 0, centro); await Task.Delay(150); Post(0x200, 0, new Point(centro.X + 60, centro.Y + 40)); }
            else palco.AoGesto(antes.Id, GestoDaPeca.Moveu, centro, 0); // o ffplay fica por cima da peça: o movimento entra pelo mesmo tratador
            await Task.Delay(700);
            r["faixa_apareceu"] = Faixa();
            (bool esquerdo, bool direito) = await CantosRetosAsync(tela);
            r["canto_esquerdo_reto"] = esquerdo;
            r["canto_direito_reto"] = direito;
            if (foto.Length > 0 && SandboxCapturar(Handle, out var onde) is { } bmp)
                using (bmp)
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        if (!v.Hospedado) { using var player = SandboxCapturar(v.Window.Handle, out var p); if (player != null) g.DrawImage(player, p.X - onde.X, p.Y - onde.Y); }
                        if (faixaDe.GetValue(palco) is FaixaDoPalco { Visible: true } f) { using var faixa = SandboxCapturar(f.Handle, out var q); if (faixa != null) g.DrawImage(faixa, q.X - onde.X, q.Y - onde.Y); }
                    }
                    bmp.Save(foto, ImageFormat.Png);
                }
            var limite = relogio.ElapsedMilliseconds + 3500;
            while (Faixa() && relogio.ElapsedMilliseconds < limite) await Task.Delay(150);
            r["faixa_sumiu"] = !Faixa();

            // campo de 2026-12-27: R, Esc, a faixa some com o teclado nela, e R, M e F não faziam mais nada. Teclas de verdade, e só com o teclado nosso.
            // sem as duas chaves verdadeiras o sandbox.ps1 reprova: "nao medido" nunca passa por certo
            r["reagir_levou_o_teclado"] = false; r["teclado_voltou_a_pagina"] = false;
            bool Tecla(byte vk)
            {
                Util.Native.GetWindowThreadProcessId(GetForegroundWindow(), out uint dono);
                if (dono != Environment.ProcessId && dono != pidAntes) return false;
                keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero);
                return true;
            }
            if (Tecla((byte)Keys.R))
            {
                await Task.Delay(700);
                r["reagir_levou_o_teclado"] = Form.ActiveForm is FaixaDoPalco { ContainsFocus: true };
                // quem clicou antes na barra lateral: ela segue sendo o controle ativo do WinForms (o clique dentro de uma página não o troca), agora escondida, e é a ela que a janela devolve o teclado
                if (_barraHost.Controls.Count > 0) { ActiveControl = _barraHost.Controls[0]; r["barra_era_a_ativa"] = true; }
                r["esc_do_campo"] = Tecla((byte)Keys.Escape);
                limite = relogio.ElapsedMilliseconds + 4500;
                await Task.Delay(300);
                while (Faixa() && relogio.ElapsedMilliseconds < limite) await Task.Delay(100);
                r["faixa_sumiu_depois_do_campo"] = !Faixa();
                await Task.Delay(300);
                r["pagina_com_foco"] = _cascaWeb != null && await _cascaWeb.ExecutarAsync("document.hasFocus()") == "true";
                bool mudo = Live()!.Mudo;
                if (Tecla((byte)Keys.M)) { await Task.Delay(500); r["teclado_voltou_a_pagina"] = Live()!.Mudo != mudo; }
                if (Live()!.Mudo != mudo) { Tecla((byte)Keys.M); await Task.Delay(200); }
            }

            // Esc de verdade, e só se o teclado for nosso (ou do ffplay desta instância): nunca no app de quem usa o PC
            Util.Native.GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == Environment.ProcessId || pid == pidAntes)
            {
                keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero);
                await Task.Delay(1000);
                r["esc_saiu"] = !_fullscreenStage;
            }
            else r["esc_saiu"] = "nao enviado: a instancia nao estava na frente";
        }
        finally
        {
            vigia.Stop();
            if (_fullscreenStage) { r["finally_tirou"] = true; ToggleFullscreen(); }
            r["ms_em_tela_cheia"] = relogio.ElapsedMilliseconds;
            SandboxTrazer(frente);
        }
        await Task.Delay(1200);
        var depois = Live()!;
        r["janela_voltou"] = Bounds == janelaAntes && WindowState == estadoAntes;
        r["layout_voltou"] = depois.NaTela == pecaAntes;
        r["pid_mantido_na_volta"] = SandboxPidDoPlayer(v) == pidAntes;
        r["janela_antes"] = Ret(janelaAntes); r["janela_depois"] = Ret(Bounds);
        r["foco_devolvido"] = GetForegroundWindow() == frente;
        if (Bounds.IntersectsWith(SystemInformation.VirtualScreen)) SandboxForaDaTela();
        return r;
    }
}

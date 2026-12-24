using MelonLoader;
using UnityEngine;

namespace PBSLoaderCommonUtils.Partida
{
    // Aviso preso na porta do ônibus: olhando para uma porta de perto (por dentro ou por fora), aparece
    // "[E] Abrir porta frontal" sobre o vão dela, e a tecla abre ou fecha aquela porta pelo comando do jogo
    // (o mesmo do painel: sem ar, a simulação de ar bloqueia e avisa).
    internal static class Interacao
    {
        const float Alcance = 2.4f;        // dos olhos ao centro do vão
        const float AnguloMaximo = 50f;    // entre o olhar e a porta

        static InteriorDoorway _alvo;
        static Vector3 _ancora;            // mundo
        internal static InteriorDoorway Alvo => _alvo;
        internal static string Texto => _alvo == null ? "" : (Interior.PortaDe(_alvo).Aberta ? "Fechar " : "Abrir ") + _alvo.Name;

        static WalkPrompt _offered;
        static int _offeredFrame = -10;

        // Um quadro de folga: o mod que mostra a mensagem pode rodar antes ou depois da Utils no mesmo quadro.
        static bool HasOffer => Time.frameCount - _offeredFrame <= 1;

        internal static void Offer(WalkPrompt prompt) => (_offered, _offeredFrame) = (prompt, Time.frameCount);

        internal static void Limpar() => _alvo = null;

        internal static void Quadro(Transform cam, bool podeAgir)
        {
            _alvo = null;
            var raiz = Veiculo.Raiz;
            if (cam == null || raiz == null || HasOffer) return;
            float melhor = float.MaxValue;
            foreach (var d in Interior.Portas)
            {
                var c = raiz.TransformPoint(Interior.CentroDaPorta(d));
                var v = c - cam.position;
                float dist = v.magnitude;
                if (dist > Alcance) continue;
                // Só o ângulo no plano: a porta é alta, olhar para cima ou para baixo não tira o aviso.
                float ang = Vector3.Angle(Vector3.ProjectOnPlane(cam.forward, raiz.up), Vector3.ProjectOnPlane(v, raiz.up));
                if (ang > AnguloMaximo && dist > 0.9f) continue;
                float nota = dist + ang / 45f;
                if (nota < melhor) { melhor = nota; _alvo = d; _ancora = c; }
            }
            if (_alvo == null) return;
            // Aceita modificadores a mais: agachado (Ctrl) ou correndo (Shift), E ainda abre a porta.
            var comb = AndarAPe.Interagir.Combinacao;
            bool apertou = podeAgir && !comb.Vazia && Input.GetKeyDown(comb.Tecla) && AndarAPe.Interagir.Segurando;
            if (apertou)
            {
                MelonLogger.Msg($"[AndarAPe] {Texto} ({Interior.PortaDe(_alvo)})");
                Comandos.Porta(Interior.PortaDe(_alvo));
            }
        }

        // ---------- desenho ----------

        static Texture2D _fundo, _tecla, _faixa;
        static GUIStyle _estTecla, _estTexto, _detailStyle;

        static Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c); t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        static GUIStyle Estilo(int tam, Color cor, FontStyle f)
        {
            var s = new GUIStyle();
            s.fontSize = tam; s.fontStyle = f; s.alignment = TextAnchor.MiddleCenter;
            s.normal.textColor = cor;
            s.wordWrap = false; s.clipping = TextClipping.Overflow;
            return s;
        }

        internal static void Desenhar()
        {
            if (!Pedestre.Andando || Event.current == null || Event.current.type != EventType.Repaint) return;
            if (HasOffer) Draw(_offered);
            else if (_alvo != null) Draw(new WalkPrompt(_ancora, Texto));
        }

        static void Draw(WalkPrompt prompt)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var sp = cam.WorldToScreenPoint(prompt.WorldAnchor);
            if (sp.z <= 0.05f) return;

            if (_fundo == null)
            {
                _fundo = Tex(new Color(0.07f, 0.07f, 0.08f, 0.88f));
                _tecla = Tex(Color.white);
                _faixa = Tex(new Color(0.84f, 0f, 0.18f, 1f)); // vermelho da PBSLoaderCommonInterface
                _estTecla = Estilo(18, Color.black, FontStyle.Bold);
                _estTexto = Estilo(18, Color.white, FontStyle.Bold);
                _detailStyle = Estilo(16, Color.white, FontStyle.Normal);
            }
            float k = Mathf.Clamp(Screen.height / 1080f, 0.75f, 2f);
            _estTecla.fontSize = Mathf.RoundToInt(18 * k);
            _estTexto.fontSize = Mathf.RoundToInt(18 * k);
            _detailStyle.fontSize = Mathf.RoundToInt(16 * k);

            bool hasDetail = !string.IsNullOrEmpty(prompt.Detail);
            string tecla = AndarAPe.Interagir.Combinacao.ToString();
            string texto = prompt.Text.ToUpperInvariant();
            var tamTexto = _estTexto.CalcSize(new GUIContent(texto));
            float h = 40f * k, pad = 12f * k, larTecla = Mathf.Max(h - 12f * k, _estTecla.CalcSize(new GUIContent(tecla)).x + 12f * k);
            float keyBlock = prompt.ShowKey ? larTecla + pad : 0f;
            float detailWidth = hasDetail ? _detailStyle.CalcSize(new GUIContent(prompt.Detail)).x : 0f;
            float detailHeight = hasDetail ? 28f * k : 0f;
            float lar = 4f * k + pad + Mathf.Max(keyBlock + tamTexto.x, detailWidth) + pad;
            // Perto demais, a âncora sai da tela; a mensagem fica na borda.
            float x = Mathf.Clamp(sp.x - lar / 2f, 8f, Mathf.Max(8f, Screen.width - lar - 8f));
            float y = Mathf.Clamp(Screen.height - sp.y - h / 2f, 8f, Screen.height - h - detailHeight - 8f);
            float left = x + 4f * k + pad;

            GUI.DrawTexture(new Rect(x, y, lar, h + detailHeight), _fundo);
            GUI.DrawTexture(new Rect(x, y, 4f * k, h + detailHeight), _faixa);
            if (prompt.ShowKey)
            {
                var rTecla = new Rect(left, y + 6f * k, larTecla, h - 12f * k);
                GUI.DrawTexture(rTecla, _tecla);
                GUI.Label(rTecla, tecla, _estTecla);
            }
            GUI.Label(new Rect(left + keyBlock, y, tamTexto.x, h), texto, _estTexto);
            if (hasDetail) GUI.Label(new Rect(left, y + h - 4f * k, detailWidth, detailHeight), prompt.Detail, _detailStyle);
            if (prompt.Progress > 0f) GUI.DrawTexture(new Rect(x, y + h + detailHeight, lar * Mathf.Clamp01(prompt.Progress), 5f * k), _tecla);
        }
    }
}

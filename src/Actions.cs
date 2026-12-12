using System.Collections.Generic;
using System.Windows.Input;

namespace ZinniaPen
{
    public static class Actions
    {
        public static readonly string[][] Presets =
        {
            new[] { "", "Nada" },
            new[] { "keys:17,90", "Desfazer (Ctrl+Z)" },
            new[] { "keys:17,89", "Refazer (Ctrl+Y)" },
            new[] { "keys:66", "Pincel (B)" },
            new[] { "keys:69", "Borracha (E)" },
            new[] { "keys:17,189", "Diminuir zoom (Ctrl −)" },
            new[] { "keys:17,187", "Aumentar zoom (Ctrl +)" },
            new[] { "keys:32", "Mão / arrastar tela (Espaço)" },
            new[] { "keys:17,83", "Salvar (Ctrl+S)" },
            new[] { "keys:17,67", "Copiar (Ctrl+C)" },
            new[] { "keys:17,86", "Colar (Ctrl+V)" },
            new[] { "keys:17", "Segurar Ctrl" },
            new[] { "keys:16", "Segurar Shift" },
            new[] { "keys:18", "Segurar Alt" },
            new[] { "mouse:left", "Clique esquerdo" },
            new[] { "mouse:right", "Clique direito" },
            new[] { "mouse:middle", "Clique do meio" },
            new[] { "mouse:double", "Duplo clique" },
            new[] { "scroll:up", "Rolar para cima" },
            new[] { "scroll:down", "Rolar para baixo" },
            new[] { "keys:175", "Aumentar volume" },
            new[] { "keys:174", "Diminuir volume" },
            new[] { "keys:179", "Tocar / pausar mídia" },
            new[] { "keys:91,68", "Mostrar área de trabalho (Win+D)" },
            new[] { "app:toggle", "Ativar / desativar a mesa" },
            new[] { "app:settings", "Abrir o Zinnia Pen" }
        };

        public static bool IsModifier(int code)
        {
            return (code >= 160 && code <= 165) || (code >= 16 && code <= 18) || code == 91 || code == 92;
        }

        public static string Describe(string action)
        {
            List<string> names = new List<string>();
            foreach (int code in Engine.KeyCodes(action))
            {
                if (code == 16 || code == 160 || code == 161) names.Add("Shift");
                else if (code == 17 || code == 162 || code == 163) names.Add("Ctrl");
                else if (code == 18 || code == 164) names.Add("Alt");
                else if (code == 165) names.Add("AltGr");
                else if (code == 91 || code == 92) names.Add("Win");
                else if (code >= 48 && code <= 57) names.Add(((char)code).ToString());
                else if (code == 32) names.Add("Espaço");
                else if (code == 187) names.Add("+");
                else if (code == 189) names.Add("−");
                else names.Add(KeyInterop.KeyFromVirtualKey(code).ToString());
            }
            return names.Count == 0 ? "Nada" : "Atalho: " + string.Join(" + ", names);
        }
    }
}

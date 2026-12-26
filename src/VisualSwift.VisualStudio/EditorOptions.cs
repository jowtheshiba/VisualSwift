using Newtonsoft.Json.Linq;

namespace VisualSwift
{
    internal sealed class EditorOptions
    {
        public bool Workspace { get; set; }
        public bool Format { get; set; }
        public bool Lint { get; set; }
        public string Linter { get; set; } = "";
        public bool Types { get; set; } = true;
        public bool Functions { get; set; } = true;
        public bool Variables { get; set; } = true;
        public bool AllSymbols => Types && Functions && Variables;
        public bool AnySymbols => Types || Functions || Variables;

        private bool Show(string type)
        {
            switch (type)
            {
                case "class": case "interface": case "enum": case "struct": case "type":
                case "namespace": case "typeParameter": return Types;
                case "method": case "function": case "macro": return Functions;
                case "parameter": case "variable": case "property": case "enumMember": return Variables;
                default: return true;
            }
        }

        // Token positions are relative to the preceding token, including across filtered runs.
        internal JArray FilterSymbols(JArray data, string[] legend)
        {
            var result = new JArray();
            if (!AnySymbols || data == null || data.Count % 5 != 0) return result;
            int lines = 0, column = 0;
            for (int i = 0; i < data.Count; i += 5)
            {
                int delta = (int)data[i], type = (int)data[i + 3];
                lines += delta;
                column = (delta == 0 ? column : 0) + (int)data[i + 1];
                if (type < 0 || type >= legend.Length || !Show(legend[type])) continue;
                result.Add(lines);
                result.Add(column);
                result.Add((int)data[i + 2]);
                result.Add(type);
                result.Add((int)data[i + 4]);
                lines = column = 0;
            }
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;

namespace XmlAttrReorder
{
    /// <summary>
    /// XML 属性顺序重排引擎。
    /// 核心思路：按纯文本扫描，不经过 XmlDocument 序列化——后者会改变引号、空白、
    /// 换行、自闭合写法等，无法满足"只改顺序、其它原样"的要求。
    ///
    /// 每个开始标签被拆成：标签名 + N 个"属性槽位" + 结尾(> 或 />)。
    /// 每个槽位 = [前导空白] + [属性本体(name="value")]。
    /// 重排时只交换属性本体的次序，前导空白留在原槽位不动——这样缩进、空格、换行
    /// 全部保持原样，改变的只有属性的先后次序。
    /// </summary>
    public static class XmlAttrReorderer
    {
        public class Result
        {
            public string Output;
            public int TagsScanned;
            public int TagsReordered;
            public int TagsNoTemplate;
            public List<string> Warnings = new List<string>();
        }

        /// <summary>从模板 XML 文本中提取"标签名 → 属性顺序列表"。</summary>
        public static Dictionary<string, List<string>> ParseTemplate(string templateText)
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < templateText.Length)
            {
                if (templateText[i] != '<') { i++; continue; }
                int end = FindTagEnd(templateText, i);
                if (end < 0) break;

                StartTag tag = ParseStartTag(templateText, i, end);
                if (tag != null && tag.Name.Length > 0 && tag.Attrs.Count > 0)
                {
                    // 同名标签在模板中出现多次：以第一次出现的顺序为准
                    if (!map.ContainsKey(tag.Name))
                    {
                        var order = new List<string>();
                        foreach (Attr a in tag.Attrs) order.Add(a.Name);
                        map[tag.Name] = order;
                    }
                }
                i = end + 1;
            }
            return map;
        }

        /// <summary>把 sourceText 的属性按 template 顺序重排。</summary>
        public static Result Reorder(string sourceText, Dictionary<string, List<string>> template)
        {
            var result = new Result();
            var sb = new StringBuilder(sourceText.Length + 256);
            int i = 0;
            int lastCopy = 0;

            while (i < sourceText.Length)
            {
                if (sourceText[i] != '<') { i++; continue; }

                // 注释 / CDATA / 处理指令 / DOCTYPE / 结束标签：整体原样跳过
                if (IsSpecialConstruct(sourceText, i))
                {
                    int specEnd = FindSpecialEnd(sourceText, i);
                    if (specEnd < 0) break;
                    i = specEnd + 1;
                    continue;
                }

                int end = FindTagEnd(sourceText, i);
                if (end < 0) break;

                StartTag tag = ParseStartTag(sourceText, i, end);
                if (tag != null && tag.Name.Length > 0 && tag.Attrs.Count > 0)
                {
                    result.TagsScanned++;

                    if (lastCopy < i) sb.Append(sourceText, lastCopy, i - lastCopy);

                    if (template.ContainsKey(tag.Name))
                    {
                        List<string> order = template[tag.Name];
                        List<Attr> reordered = ApplyOrder(tag.Attrs, order);
                        if (!SameOrder(tag.Attrs, reordered))
                        {
                            result.TagsReordered++;
                            AppendTag(sb, sourceText, tag, reordered);
                        }
                        else
                        {
                            sb.Append(sourceText, i, end - i + 1);
                        }
                    }
                    else
                    {
                        result.TagsNoTemplate++;
                        sb.Append(sourceText, i, end - i + 1);
                    }

                    lastCopy = end + 1;
                }

                i = end + 1;
            }

            if (lastCopy < sourceText.Length)
                sb.Append(sourceText, lastCopy, sourceText.Length - lastCopy);

            result.Output = sb.ToString();
            return result;
        }

        /// <summary>
        /// 按模板顺序排列属性。匹配规则：先精确匹配属性名；找不到时再尝试去掉命名空间前缀匹配
        /// （如模板写 name，目标写 ns:name 也能匹配）。模板未列出的属性保持原相对顺序放后面。
        /// </summary>
        private static List<Attr> ApplyOrder(List<Attr> attrs, List<string> order)
        {
            var result = new List<Attr>();
            var used = new bool[attrs.Count];

            foreach (string name in order)
            {
                // 第一轮：精确匹配
                for (int k = 0; k < attrs.Count; k++)
                    if (!used[k] && string.Equals(attrs[k].Name, name, StringComparison.OrdinalIgnoreCase))
                    { result.Add(attrs[k]); used[k] = true; }

                // 第二轮：去掉命名空间前缀后匹配
                for (int k = 0; k < attrs.Count; k++)
                    if (!used[k] && string.Equals(LocalName(attrs[k].Name), name, StringComparison.OrdinalIgnoreCase))
                    { result.Add(attrs[k]); used[k] = true; }
            }
            for (int k = 0; k < attrs.Count; k++)
                if (!used[k]) result.Add(attrs[k]);

            return result;
        }

        private static string LocalName(string name)
        {
            int colon = name.IndexOf(':');
            return colon >= 0 && colon + 1 < name.Length ? name.Substring(colon + 1) : name;
        }

        private static bool SameOrder(List<Attr> a, List<Attr> b)
        {
            if (a.Count != b.Count) return false;
            for (int k = 0; k < a.Count; k++)
                if (!ReferenceEquals(a[k], b[k])) return false;
            return true;
        }

        /// <summary>
        /// 输出一个开始标签：按槽位依次写"原槽位的前导空白 + 新属性的本体"。
        /// 空白留在原槽位，不随属性移动，因此缩进/空格/换行完全保持原样。
        /// </summary>
        private static void AppendTag(StringBuilder sb, string src, StartTag tag, List<Attr> attrs)
        {
            sb.Append(src, tag.TagStart, tag.NameEnd - tag.TagStart); // "<" + 标签名
            for (int k = 0; k < attrs.Count; k++)
            {
                Attr slot = tag.Attrs[k];       // 原槽位：提供空白
                Attr body = attrs[k];           // 新属性：提供本体
                sb.Append(src, slot.WsStart, slot.WsEnd - slot.WsStart);
                sb.Append(src, body.BodyStart, body.BodyEnd - body.BodyStart);
            }
            sb.Append(src, tag.EndStart, tag.End - tag.EndStart + 1); // ">"/"/>"
        }

        // ---- 文本扫描辅助 ----

        private static bool IsSpecialConstruct(string s, int i)
        {
            if (i + 1 >= s.Length) return false;
            if (s[i + 1] == '/') return true;
            if (s[i + 1] == '?') return true;
            if (s[i + 1] == '!') return true;
            return false;
        }

        private static int FindSpecialEnd(string s, int i)
        {
            if (i + 3 < s.Length && s[i + 1] == '!' && s[i + 2] == '-' && s[i + 3] == '-')
            {
                int p = s.IndexOf("-->", i + 4, StringComparison.Ordinal);
                return p >= 0 ? p + 2 : -1;
            }
            if (i + 8 < s.Length && s[i + 1] == '!' && string.CompareOrdinal(s, i + 2, "[CDATA[", 0, 7) == 0)
            {
                int p = s.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                return p >= 0 ? p + 2 : -1;
            }
            if (s[i + 1] == '?')
            {
                int p = s.IndexOf("?>", i + 2, StringComparison.Ordinal);
                return p >= 0 ? p + 1 : -1;
            }
            int j = i + 2;
            int bracket = 0;
            while (j < s.Length)
            {
                char c = s[j];
                if (c == '[') bracket++;
                else if (c == ']') bracket--;
                else if (c == '>' && bracket == 0) return j;
                j++;
            }
            return -1;
        }

        /// <summary>找到标签的 '>' 下标，跳过引号内的 '>'。</summary>
        private static int FindTagEnd(string s, int i)
        {
            char quote = '\0';
            for (int j = i + 1; j < s.Length; j++)
            {
                char c = s[j];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '>') return j;
            }
            return -1;
        }

        private class Attr
        {
            public string Name;
            public int WsStart;    // 前导空白起点
            public int WsEnd;      // 前导空白终点 = 属性本体起点
            public int BodyStart;  // 属性本体起点
            public int BodyEnd;    // 属性本体终点
        }

        private class StartTag
        {
            public int TagStart;
            public int NameEnd;
            public int EndStart;
            public int End;
            public string Name;
            public List<Attr> Attrs = new List<Attr>();
        }

        private static StartTag ParseStartTag(string s, int tagStart, int end)
        {
            var tag = new StartTag { TagStart = tagStart, End = end };

            int p = tagStart + 1;
            int nameStart = p;
            while (p < end && !char.IsWhiteSpace(s[p]) && s[p] != '/' && s[p] != '>') p++;
            tag.NameEnd = p;
            tag.Name = s.Substring(nameStart, p - nameStart);

            while (p < end)
            {
                int wsStart = p;
                while (p < end && char.IsWhiteSpace(s[p])) p++;
                if (p >= end) break;
                if (s[p] == '/') break;

                int bodyStart = p;
                int nameBeg = p;
                while (p < end && !char.IsWhiteSpace(s[p]) && s[p] != '=' && s[p] != '/' && s[p] != '>') p++;
                if (p == nameBeg) { p++; continue; }
                string attrName = s.Substring(nameBeg, p - nameBeg);

                int q = p;
                while (q < end && char.IsWhiteSpace(s[q])) q++;
                if (q < end && s[q] == '=')
                {
                    q++;
                    while (q < end && char.IsWhiteSpace(s[q])) q++;
                    if (q < end && (s[q] == '"' || s[q] == '\''))
                    {
                        char quote = s[q++];
                        while (q < end && s[q] != quote) q++;
                        if (q < end) q++;
                    }
                    else
                    {
                        while (q < end && !char.IsWhiteSpace(s[q]) && s[q] != '>') q++;
                    }
                    p = q;
                }
                else
                {
                    p = nameBeg + attrName.Length;
                }

                tag.Attrs.Add(new Attr
                {
                    Name = attrName,
                    WsStart = wsStart,
                    WsEnd = bodyStart,
                    BodyStart = bodyStart,
                    BodyEnd = p
                });
            }

            tag.EndStart = tag.Attrs.Count > 0 ? tag.Attrs[tag.Attrs.Count - 1].BodyEnd : tag.NameEnd;
            return tag;
        }
    }
}

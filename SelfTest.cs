using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace XmlAttrReorder
{
    /// <summary>内置自检：构造涵盖各种边界的 XML，验证只改属性顺序、其它原样。</summary>
    internal static class SelfTest
    {
        public static void Run(string logPath)
        {
            var log = new StringBuilder();
            int pass = 0, fail = 0;

            // 模板：定义 Device / Point 两个标签的属性顺序
            const string template =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<Root>\n" +
                "  <Device name=\"x\" type=\"y\" id=\"z\" enabled=\"1\"/>\n" +
                "  <Point addr=\"a\" val=\"b\" type=\"c\"/>\n" +
                "  <Unlisted foo=\"1\" bar=\"2\"/>\n" +
                "</Root>\n";

            // 用例1：单行属性，顺序完全颠倒
            Check(log, ref pass, ref fail, "单行属性颠倒",
                "<Device id=\"z\" enabled=\"1\" type=\"y\" name=\"x\"/>",
                "<Device name=\"x\" type=\"y\" id=\"z\" enabled=\"1\"/>", template);

            // 用例2：属性跨多行、缩进与换行原样保留
            Check(log, ref pass, ref fail, "多行属性+缩进",
                "<Device\n    id=\"z\"\n    name=\"x\">\n  <Point val=\"b\" addr=\"a\" type=\"c\"/>\n</Device>",
                "<Device\n    name=\"x\"\n    id=\"z\">\n  <Point addr=\"a\" val=\"b\" type=\"c\"/>\n</Device>", template);

            // 用例3：单引号、属性值含 '>'、注释、CDATA、处理指令
            Check(log, ref pass, ref fail, "单引号/特殊结构",
                "<?pi a=\"1\"?>\n<!-- comment attr=\"x\" -->\n<Device id='z' type='y>special' name=\"x\" enabled='1'/>\n<![CDATA[ <Device id=\"keep\"/> ]]>",
                "<?pi a=\"1\"?>\n<!-- comment attr=\"x\" -->\n<Device name=\"x\" type='y>special' id='z' enabled='1'/>\n<![CDATA[ <Device id=\"keep\"/> ]]>", template);

            // 用例4：模板未定义的标签保持原样
            Check(log, ref pass, ref fail, "模板未覆盖标签",
                "<Other b=\"2\" a=\"1\"/>",
                "<Other b=\"2\" a=\"1\"/>", template);

            // 用例5：模板未列出的属性放后面、保持相对顺序
            Check(log, ref pass, ref fail, "未列出属性保持原序",
                "<Device extra=\"9\" id=\"z\" name=\"x\" other=\"8\"/>",
                "<Device name=\"x\" id=\"z\" extra=\"9\" other=\"8\"/>", template);

            // 用例6：文本内容、空白、换行完全不变
            Check(log, ref pass, ref fail, "文本与空白原样",
                "  <Device id=\"z\" name=\"x\"/>  \ntext  <Point type=\"c\" addr=\"a\" val=\"b\"/>  ",
                "  <Device name=\"x\" id=\"z\"/>  \ntext  <Point addr=\"a\" val=\"b\" type=\"c\"/>  ", template);

            // 用例7：多个连续空格、Tab，属性片段整体移动
            Check(log, ref pass, ref fail, "连续空格与Tab（空白留原位）",
                "<Device  id=\"z\"\tname=\"x\"  type=\"y\" enabled=\"1\"   />",
                "<Device  name=\"x\"\ttype=\"y\"  id=\"z\" enabled=\"1\"   />", template);

            // 用例8：同名标签多次出现都要重排
            Check(log, ref pass, ref fail, "同名标签多次",
                "<Device id=\"1\" name=\"a\"/>\n<Device id=\"2\" name=\"b\"/>",
                "<Device name=\"a\" id=\"1\"/>\n<Device name=\"b\" id=\"2\"/>", template);

            // 用例9：自闭合 / 非自闭合 / 带命名空间的属性
            Check(log, ref pass, ref fail, "命名空间属性",
                "<Device ns:id=\"z\" ns:name=\"x\" type=\"y\" enabled=\"1\"/>",
                "<Device ns:name=\"x\" type=\"y\" ns:id=\"z\" enabled=\"1\"/>", template);

            // 用例10~12：多形态同名标签合并（commpara ITEM 场景）
            // 骨架取首次出现（id,value,path,desc）；ld/ln/doName 固定插到 desc 前、相互按 ld→ln→doName；
            // 其它新属性追加尾部
            const string multiTemplate =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<R>\n" +
                "  <ITEM id=\"1\" value=\"v\" path=\"p\" desc=\"d\"/>\n" +
                "  <ITEM id=\"2\" value=\"v\" ld=\"L\" ln=\"N\" desc=\"d\"/>\n" +
                "  <ITEM id=\"3\" value=\"v\" doName=\"D\" desc=\"d\"/>\n" +
                "</R>\n";

            // 用例10：ld/ln/doName 三者同现且源里乱序 → 按固定序插到 desc 前
            Check(log, ref pass, ref fail, "多形态合并：ld/ln/doName 固定序",
                "<ITEM id=\"5\" doName=\"D\" ln=\"N\" ld=\"L\" desc=\"d\"/>",
                "<ITEM id=\"5\" ld=\"L\" ln=\"N\" doName=\"D\" desc=\"d\"/>", multiTemplate);

            // 用例11：模板未出现的新属性（chnl/prompt/val）保持原相对顺序放尾部
            Check(log, ref pass, ref fail, "多形态合并：未列出属性追加尾部",
                "<ITEM chnl=\"c\" prompt=\"p\" val=\"x\" id=\"5\"/>",
                "<ITEM id=\"5\" chnl=\"c\" prompt=\"p\" val=\"x\"/>", multiTemplate);

            // 用例12：骨架形态（普通点）行为不变
            Check(log, ref pass, ref fail, "多形态合并：骨架形态不变",
                "<ITEM desc=\"d\" value=\"v\" id=\"5\"/>",
                "<ITEM id=\"5\" value=\"v\" desc=\"d\"/>", multiTemplate);

            // 用例13~14：源文件里注释内的标签也按规则重排（拼名规则与模板侧一致）
            // 模板里的注释 ITEM 被 ParseTemplate 记录为 --<ITEM 拼名标签，重排时注释内标签用同名规则查表
            const string reorderCommentTemplate =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<R>\n" +
                "  <!--<ITEM id=\"1\" value=\"v\" path=\"p\" desc=\"d\"/>-->\n" +
                "  <ITEM id=\"2\" value=\"v\" desc=\"d\"/>\n" +
                "</R>\n";

            // 用例13：注释内乱序 ITEM → 按 --<ITEM 规则重排，注释外壳原样
            Check(log, ref pass, ref fail, "重排注释：内部乱序ITEM按规则重排",
                "<R><!--<ITEM path=\"p\" desc=\"d\" id=\"2\" value=\"v\"/>--></R>",
                "<R><!--<ITEM id=\"2\" value=\"v\" path=\"p\" desc=\"d\"/>--></R>", reorderCommentTemplate);

            // 用例14：纯文字注释原样，注释后的正常标签照常重排
            Check(log, ref pass, ref fail, "重排注释：纯文字注释原样",
                "<R><!-- DJKQ6100--><ITEM desc=\"d\" value=\"v\" id=\"5\"/></R>",
                "<R><!-- DJKQ6100--><ITEM id=\"5\" value=\"v\" desc=\"d\"/></R>", reorderCommentTemplate);

            log.AppendLine();
            log.AppendLine("结果：通过 " + pass + "，失败 " + fail);

            string outText = log.ToString();
            Console.Write(outText);
            if (!string.IsNullOrEmpty(logPath))
            {
                File.WriteAllText(logPath, outText, new UTF8Encoding(false));
                Console.WriteLine("日志已写入：" + logPath);
            }
            Environment.ExitCode = fail == 0 ? 0 : 1;
        }

        private static void Check(StringBuilder log, ref int pass, ref int fail, string name, string input, string expected, string template)
        {
            var map = XmlAttrReorderer.ParseTemplate(template);
            XmlAttrReorderer.Result r = XmlAttrReorderer.Reorder(input, map);
            bool ok = r.Output == expected;
            if (ok) pass++; else fail++;
            log.AppendLine("[" + (ok ? "PASS" : "FAIL") + "] " + name);
            if (!ok)
            {
                log.AppendLine("  期望: " + Show(expected));
                log.AppendLine("  实际: " + Show(r.Output));
            }
        }

        private static string Show(string s)
        {
            return s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }
    }
}

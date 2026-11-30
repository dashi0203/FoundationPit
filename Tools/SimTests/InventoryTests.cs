using FoundationPit.Sim;

static class InventoryTests
{
    public static void Run(System.Action<bool, string, string> check)
    {
        var inv = new Inventory(10, 6);
        var manual = inv.Add("manual", 2, 3);
        var strap = inv.Add("straps", 1, 2);
        check(manual != null && manual.X == 0 && manual.Y == 0, "背包：手册放在左上角", "");
        check(strap != null && strap.X == 2 && strap.Y == 0, "背包：下一件放在旁边", $"{strap?.X},{strap?.Y}");
        check(!inv.Move(strap, 1, 0, false), "背包：不能和别的东西重叠", "");
        check(!inv.Move(strap, 9, 5, false), "背包：不能出界", "");
        check(inv.Move(strap, 8, 5, true) && strap.W == 2 && strap.H == 1, "背包：转 90° 以后能横着放在底边", $"{strap.W}x{strap.H}");
        check(inv.At(9, 5) == strap && inv.At(0, 2) == manual && inv.At(5, 3) == null, "背包：按格子找东西", "");
        var big = new Inventory(2, 2);
        check(big.Add("a", 2, 2) != null && big.Add("b", 1, 1) == null, "背包：满了放不下", "");

        var t = LocTable.Parse("# comment\nHello\t你好\nSold {0} for ${1}\t{0} 卖了 ${1}\nLine\\nbreak\t换\\n行\nEmpty\t\n");
        check(t.Get("Hello") == "你好" && t.Get("Missing") == "Missing", "翻译表：查得到用译文，查不到原样显示", "");
        check(string.Format(t.Get("Sold {0} for ${1}"), "lathe", 60) == "lathe 卖了 $60", "翻译表：模板参数按位置填", "");
        check(t.Get("Line\nbreak") == "换\n行" && !t.Has("Empty"), "翻译表：\\n 转换行，空译文不算", "");
    }
}

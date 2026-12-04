# -*- coding: utf-8 -*-
"""
验证字符串落盘.py —— 确认某段源码里的中文字面量**真的编进了 DLL**。

────────────────────────────────────────────────────────────────────────
为什么需要这个脚本（这是踩过的坑，不是假想）：

.NET 程序集的元数据里，字符串字面量存的是 **UTF-16-LE**（每个字符 2 字节），
不是 UTF-8。我曾在验证一次改动时按 UTF-8 去搜，搜不到就判定「dotnet build
忽略了源码改动」，结果白折腾了一轮 —— 删 bin/obj、加 --no-incremental 全做了，
最后发现字符串好端端躺在 offset 302,617 处，只是编码搜索用错了。

所以这个脚本固定按 UTF-16-LE 搜，并且**同时**试 UTF-8 作为对照 ——
若 UTF-8 命中而 UTF-16-LE 未命中，说明命中的是别的资源（比如嵌入的 xml），
不是 C# 字符串字面量，这个区分很重要。
────────────────────────────────────────────────────────────────────────

用法：
    python 验证字符串落盘.py <dll路径> <字符串1> [<字符串2> ...]

退出码：
    0 = 全部命中（UTF-16-LE）
    1 = 有未命中的（会逐条列出）
    2 = 用法错误 / 文件不存在
"""
import sys
import os


def find_all(haystack: bytes, needle: bytes):
    """返回 needle 在 haystack 里所有出现的偏移（不重叠匹配）。"""
    out = []
    start = 0
    while True:
        i = haystack.find(needle, start)
        if i < 0:
            return out
        out.append(i)
        start = i + 1


def main(argv):
    if len(argv) < 3:
        print("用法: python 验证字符串落盘.py <dll路径> <字符串1> [<字符串2> ...]")
        return 2

    dll = argv[1]
    if not os.path.isfile(dll):
        print("找不到文件: " + dll)
        return 2

    with open(dll, "rb") as f:
        raw = f.read()

    print("目标 DLL : " + dll)
    print("大小     : {:,} 字节".format(len(raw)))
    print("mtime    : " + __import__("datetime").datetime.fromtimestamp(
        os.path.getmtime(dll)).strftime("%Y-%m-%d %H:%M:%S"))
    print("-" * 70)

    missing = []
    for s in argv[2:]:
        b16 = s.encode("utf-16-le")
        b8 = s.encode("utf-8")
        hits16 = find_all(raw, b16)
        hits8 = find_all(raw, b8)

        if hits16:
            offs = ", ".join("0x{:X}".format(o) for o in hits16[:5])
            more = "" if len(hits16) <= 5 else " …共 {} 处".format(len(hits16))
            print("[OK ] {}  (UTF-16-LE ×{}) @ {}{}".format(s, len(hits16), offs, more))
        else:
            missing.append(s)
            extra = ""
            if hits8:
                extra = "  ⚠ 但 UTF-8 命中 {} 处 —— 那是嵌入资源，不是 C# 字面量".format(len(hits8))
            print("[MISS] {}{}".format(s, extra))

    print("-" * 70)
    if missing:
        print("未命中 {} 条 —— 改动没有进 DLL，或字面量被编译器优化掉了。".format(len(missing)))
        return 1
    print("全部命中 {} 条。".format(len(argv) - 2))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

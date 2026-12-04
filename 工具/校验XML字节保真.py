# -*- coding: utf-8 -*-
"""
校验XML字节保真.py —— 改完 XML 之后必须过的那一关（模板 §2 / §3.2.4 的落地版）。

────────────────────────────────────────────────────────────────────────
为什么需要它：中文 XML 最容易在「看不见的地方」被改坏 —— 差几个字节，
肉眼完全看不出来，但补丁已经失效。

四步判据（缺一不可）：
  ① 能解析      —— `ET.fromstring` 是**唯一权威判据**
  ② BOM 一致    —— 与 git HEAD 版本比对；BOM 只能看原始字节
                   （在 utf-8-sig 解码之后判断 BOM，恒为假）
  ③ 换行一致    —— 与 git HEAD 版本比对。文本模式 open(p,'w') 在 Windows
                   下会把 \\n 悄悄改成 \\r\\n，改完就和原文件不是同一份了
  ④ 只改了预期处 —— 与 git HEAD 版本比对「非空白文本签名」，
                   列出新增/删除/修改的文本节点

⚠ **不要用 `count(b'<') == count(b'>')` 判断文件有没有被改坏。**
  文本里的箭头 `->`、注释里的 `-->` 会让 `>` 天然多于 `<`
  （模板附录 A 第 29 条：实测某文件剥掉注释后仍是 <863 / >928）。
────────────────────────────────────────────────────────────────────────

用法（在仓库根目录跑）：
    python 工具/校验XML字节保真.py Patches/xxx.xml [Patches/yyy.xml ...]
    python 工具/校验XML字节保真.py --all Patches        # 校验整个目录下所有 xml

退出码：0 全过 / 1 有失败 / 2 用法错误
"""
import io
import os
import subprocess
import sys
import xml.etree.ElementTree as ET


def read_git_head(repo_root, relpath):
    """取 git HEAD 里那份文件的原始字节；不在 git 里或是新文件则返回 None。"""
    try:
        r = subprocess.run(
            ["git", "show", "HEAD:" + relpath.replace("\\", "/")],
            cwd=repo_root, capture_output=True)
        if r.returncode == 0:
            return r.stdout
        return None
    except Exception:
        return None


def sig(raw):
    """非空白文本签名：[(tag, 去空白后的文本), ...]。用来判断「只改了预期的地方」。"""
    try:
        root = ET.fromstring(raw.decode("utf-8-sig"))
    except Exception:
        return None
    out = []
    for e in root.iter():
        if e.text and e.text.strip():
            out.append((e.tag, e.text.strip()))
        if e.tail and e.tail.strip():
            out.append((e.tag + "/tail", e.tail.strip()))
    return out


def check_one(repo_root, path, problems, changes):
    full = os.path.join(repo_root, path) if not os.path.isabs(path) else path
    rel = os.path.relpath(full, repo_root).replace("\\", "/")
    name = os.path.basename(full)

    if not os.path.isfile(full):
        problems.append((name, "文件不存在: " + full))
        return

    with open(full, "rb") as f:
        now = f.read()
    old = read_git_head(repo_root, rel)

    # ① 能解析
    try:
        ET.fromstring(now.decode("utf-8-sig").encode("utf-8"))
        ok_parse = True
    except Exception as e:
        ok_parse = False
        problems.append((name, "① 解析失败: " + str(e)))

    # ② BOM 一致
    bom_now = now.startswith(b"\xef\xbb\xbf")
    if old is not None:
        bom_old = old.startswith(b"\xef\xbb\xbf")
        if bom_now != bom_old:
            problems.append((name, "② BOM 变了: 改前 {} → 改后 {}".format(
                "有" if bom_old else "无", "有" if bom_now else "无")))

    # ③ 换行风格一致
    #
    # ⚠ 2026-12-04 订正：这里原先比对「CRLF 的**数量**必须与 git HEAD 相同」，
    #   那个判据是**错的**。凡是有意把「真实换行」改成官方写法「字面 \n」的改动，
    #   每换一条就让 CRLF 少一对 —— 数量必然变，但换行风格没变，文件也没坏。
    #   实测因此对 CoreZh 的 12 个对齐文件误报了 8 条。
    #
    #   正确判据是「**风格**不变」：原文件是全 CRLF（crlf == lf），改完仍须全 CRLF；
    #   反过来原来混 LF 的，改完也不能悄悄变成全 CRLF。
    crlf_now = now.count(b"\r\n")
    lf_now = now.count(b"\n")
    if old is not None:
        crlf_old = old.count(b"\r\n")
        lf_old = old.count(b"\n")
        mixed_old = (crlf_old != lf_old)      # True = 有裸 LF，即混合
        mixed_now = (crlf_now != lf_now)
        style_old = "混合(含裸LF)" if mixed_old else "全CRLF"
        style_now = "混合(含裸LF)" if mixed_now else "全CRLF"
        if style_old != style_now:
            problems.append((name, "③ 换行风格变了: 改前 {} (CRLF={} LF={}) → 改后 {} (CRLF={} LF={})".format(
                style_old, crlf_old, lf_old, style_now, crlf_now, lf_now)))

    # ④ 文本签名差异
    if old is not None and ok_parse:
        s_old = sig(old)
        s_now = sig(now)
        if s_old is not None and s_now is not None:
            set_old = set(s_old)
            set_now = set(s_now)
            added = [x for x in s_now if x not in set_old]
            removed = [x for x in s_old if x not in set_now]
            if added or removed:
                changes.append((name, len(added), len(removed), added[:4], removed[:4]))

    status = "✅" if ok_parse else "❌"
    bom_tag = "BOM" if bom_now else "无BOM"
    nl_tag = "全CRLF" if crlf_now == lf_now else ("LF" if crlf_now == 0 else "混合")
    print("  {} {:<52} {:<8} {:<5} {:>9,} 字节".format(status, name, bom_tag, nl_tag, len(now)))


def main(argv):
    if len(argv) < 2:
        print("用法: python 工具/校验XML字节保真.py <文件...>")
        print("      python 工具/校验XML字节保真.py --all <目录>")
        return 2

    repo_root = os.getcwd()

    if argv[1] == "--all":
        target_dir = argv[2] if len(argv) > 2 else "."
        files = []
        for root, _dirs, names in os.walk(os.path.join(repo_root, target_dir)):
            for n in names:
                if n.lower().endswith(".xml"):
                    files.append(os.path.relpath(os.path.join(root, n), repo_root))
        files.sort()
    else:
        files = argv[1:]

    print("=" * 78)
    print("XML 字节保真校验 · {} 个文件 · 仓库 {}".format(len(files), repo_root))
    print("=" * 78)

    problems = []
    changes = []
    for p in files:
        check_one(repo_root, p, problems, changes)

    print("-" * 78)

    if changes:
        print("④ 与 git HEAD 的文本差异（确认这些都你在预期内）：")
        for name, na, nr, a, r in changes:
            print("   {} : +{} 处 / -{} 处".format(name, na, nr))
            for x in a:
                txt = x[1][:70].replace("\n", " ")
                print("      + [{}] {}".format(x[0], txt))
            for x in r:
                txt = x[1][:70].replace("\n", " ")
                print("      - [{}] {}".format(x[0], txt))
        print("-" * 78)

    if problems:
        print("发现问题 {} 条：".format(len(problems)))
        for name, msg in problems:
            print("   [{}] {}".format(name, msg))
        return 1

    print("① 解析 / ② BOM / ③ 换行 —— 全部通过。")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

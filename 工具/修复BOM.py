# -*- coding: utf-8 -*-
"""
修复BOM.py —— 把被编辑工具悄悄剥掉的 UTF-8 BOM 补回来。

────────────────────────────────────────────────────────────────────────
为什么需要它（2026-12-04 实测事故）：

  用通用的文本编辑工具（本机的 edit / write）改一个**带 UTF-8 BOM** 的 XML，
  写回时 BOM 会被**静默剥掉** —— 文件大小几乎不变、肉眼与编辑器回显都看不出来，
  但「仓库里的字节」与「部署进 Mods 的字节」从此不是同一份，
  之前记录的所有 SHA256 校验都失去意义（模板 §2 与工作区守则都警告过这件事）。

  实际发生在 RimWorld-CoreZh-GNH 的
  `Languages/ChineseSimplified (简体中文)/DefInjected/QuestScriptDef/Script_ShuttleCrash_Rescue.xml`
  —— 只改了一行译文，BOM 就没了。

判据：**以 git HEAD 那一版为准**。
  · HEAD 有 BOM、当前没有  → 补上（这就是本脚本的动作）
  · HEAD 没有、当前有      → 不改（本脚本只管补，不管删 —— 删除要人工判断）
  · 两者一致               → 什么都不做

⚠ 不使用「一律加 BOM」的做法：那会给本来没 BOM 的文件加上，
  同样破坏与历史的字节一致性。方向必须由 `git show HEAD:` 决定。

用法（在仓库根目录跑）：
    python 工具/修复BOM.py <文件...>
    python 工具/修复BOM.py --check <文件...>     # 只报不改，退出码 1 表示有缺

退出码：0 = 不需要改或已改好 / 1 = --check 模式下发现缺 BOM / 2 = 用法错误
"""
import os
import subprocess
import sys

BOM = b"\xef\xbb\xbf"


def head_bytes(repo_root, relpath):
    try:
        r = subprocess.run(["git", "show", "HEAD:" + relpath.replace("\\", "/")],
                           cwd=repo_root, capture_output=True)
        return r.stdout if r.returncode == 0 else None
    except Exception:
        return None


def main(argv):
    if len(argv) < 2:
        print("用法: python 工具/修复BOM.py [--check] <文件...>")
        return 2

    check_only = False
    args = argv[1:]
    if args and args[0] == "--check":
        check_only = True
        args = args[1:]

    repo_root = os.getcwd()
    need_fix = []
    fixed = []
    ok = []

    for p in args:
        full = p if os.path.isabs(p) else os.path.join(repo_root, p)
        if not os.path.isfile(full):
            print("  ⚠ 跳过（不存在）: " + p)
            continue
        rel = os.path.relpath(full, repo_root)

        with open(full, "rb") as f:
            now = f.read()
        old = head_bytes(repo_root, rel)

        bom_now = now.startswith(BOM)
        if old is None:
            print("  ? {}  (不在 git HEAD 里，无法判断应有状态)".format(os.path.basename(full)))
            continue
        bom_old = old.startswith(BOM)

        if bom_old and not bom_now:
            need_fix.append(full)
            if not check_only:
                with open(full, "wb") as f:
                    f.write(BOM + now)
                    f.flush()
                    os.fsync(f.fileno())
                # 立刻重读复核（不能只信写入调用）
                with open(full, "rb") as f:
                    after = f.read()
                assert after.startswith(BOM), "写完仍然没有 BOM: " + full
                assert after[3:] == now, "补 BOM 时正文被改动了: " + full
                fixed.append(os.path.basename(full))
        elif not bom_old and bom_now:
            print("  ⚠ {}  当前有 BOM 但 HEAD 没有 —— 本脚本不删，请人工确认".format(
                os.path.basename(full)))
        else:
            ok.append(os.path.basename(full))

    for n in ok:
        print("  ✅ " + n)
    for n in fixed:
        print("  🔧 已补 BOM: " + n)
    for full in need_fix:
        if check_only:
            print("  ❌ 缺 BOM: " + os.path.basename(full))

    if check_only and need_fix:
        print("共 {} 个文件缺 BOM。".format(len(need_fix)))
        return 1
    if fixed:
        print("共补回 {} 个文件的 BOM。".format(len(fixed)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

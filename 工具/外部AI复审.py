#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
外部 AI 复审 —— 用 RelayRax 上的 Gemini / Claude / Grok 做交叉验证

## 为什么要有这个

自审有盲区：**同一个人（或同一个模型）复查自己的判断，会重复自己的错**。
2026-12-03 一天之内踩了 100 次判据错误，其中相当一部分是「我以为我查过了」。

用**不同厂商的模型**做交叉复审，能抓出：
- 逻辑漏洞（"你这个判据推不出那个结论"）
- 事实错误（"RimWorld 里 X 不是这么工作的"）
- 遗漏（"你只查了 A，没查 B"）

## key 从哪来

`~/.dsh/.credentials.yaml` 的 `refs:` 段，**值是明文 API key**（实测长度 51，`sk-` 开头）。
**不要打印 key，不要写进任何提交。**

## 实测可用的模型（2026-12-03）

| provider | 模型 | 状态 |
|---|---|---|
| **Gemini** | `gemini-4-carbon` / `gemini-4-hydrogen` / `gemini-4-neon`（各有 `-high`/`-low`/`-medium`） | **✅ 可用** |
| **Claude** | `claude-fable-5` / `claude-opus-4-6`…`5-5` / `claude-sonnet-4-6` / `sonnet-5` / `sonnet-5-5` | **✅ 可用** |
| **Grok** | `grok-4.5` … | **✅ 可用** |
| **GPT** | — | **❌ key 的分组无权限（403「无权访问 GPT Ultrafast 分组」）** |

## 用法

```bash
# 单次提问
python 工具/外部AI复审.py --model gemini-4-carbon --prompt "……"

# 复审一个文件（把文件内容一起发过去）
python 工具/外部AI复审.py --model claude-sonnet-5 --file 源码/GraphicCollectionEmptyFolderFallback.cs \
    --prompt "这段代码在 1.7 上有什么隐患？"

# 三模型同时复审同一份东西（交叉验证）
python 工具/外部AI复审.py --file 文档/审查记录.md --prompt "找出其中的判据错误" --models gemini-4-carbon,claude-sonnet-5,grok-4.5

# 列可用模型
python 工具/外部AI复审.py --list
```

## 成本口径

按 token 计费（`usage` 字段会打出来）。一次复审通常 1k~50k tokens。
**大文件要截断** —— 默认上限 60,000 字符（约 20k tokens），可用 `--max-chars` 调整。
"""

import argparse
import io
import json
import os
import re
import sys
import urllib.error
import urllib.request

sys.stdout.reconfigure(encoding="utf-8")

BASE = "https://relayrax.com"
CRED = os.path.expanduser("~/.dsh/.credentials.yaml")

# provider → (key 名, 默认模型)
PROVIDERS = {
    "gemini": ("RELAYRAX_GEMINI_API_KEY", "gemini-4-carbon"),
    "claude": ("RELAYRAX_CLAUDE_API_KEY", "claude-sonnet-5"),
    "grok": ("RELAYRAX_GROK_API_KEY", "grok-4.5"),
    "gpt": ("RELAYRAX_GPT_API_KEY", None),          # 权限受限，留着备将来
}


def load_keys():
    """从 .credentials.yaml 的 refs 段读 key。**不打印。**"""
    if not os.path.isfile(CRED):
        return {}
    t = io.open(CRED, encoding="utf-8", errors="ignore").read()
    i = t.find("refs:")
    if i < 0:
        return {}
    return dict(re.findall(r"^\s{2}([A-Z_]+):\s*(\S+)\s*$", t[i:], re.M))


def http(url, key, payload=None, method="GET", timeout=180):
    data = json.dumps(payload).encode() if payload else None
    req = urllib.request.Request(url, data=data, method=method, headers={
        "Authorization": "Bearer " + key,
        "Content-Type": "application/json",
    })
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, r.read().decode("utf-8", errors="ignore")
    except urllib.error.HTTPError as e:
        return e.code, e.read(600).decode("utf-8", errors="ignore")
    except Exception as e:
        return None, "%s: %s" % (type(e).__name__, str(e)[:200])


def list_models():
    keys = load_keys()
    for prov, (env, _) in PROVIDERS.items():
        k = keys.get(env)
        if not k:
            print("  %-8s ❌ 没有 key（%s）" % (prov, env))
            continue
        st, body = http(BASE + "/v1/models", k)
        if st != 200:
            print("  %-8s ⚠ HTTP %s  %s" % (prov, st, body[:130].replace("\n", " ")))
            continue
        try:
            ids = [m["id"] for m in json.loads(body).get("data", [])]
        except Exception:
            print("  %-8s ⚠ 响应无法解析" % prov)
            continue
        print("  %-8s ✅ %d 个: %s" % (prov, len(ids), ", ".join(ids[:10]) + (" …" if len(ids) > 10 else "")))


def ask(model, key, prompt, max_tokens=4000, temperature=0.2):
    payload = {
        "model": model,
        "messages": [{"role": "user", "content": prompt}],
        "max_tokens": max_tokens,
        "temperature": temperature,
    }
    st, body = http(BASE + "/v1/chat/completions", key, payload, method="POST")
    if st != 200:
        return False, "HTTP %s: %s" % (st, body[:400]), {}
    try:
        d = json.loads(body)
        msg = d.get("choices", [{}])[0].get("message", {})
        content = msg.get("content") or msg.get("reasoning_content") or ""
        return True, content, d.get("usage", {})
    except Exception as e:
        return False, "%s: %s" % (type(e).__name__, e), {}


def main():
    ap = argparse.ArgumentParser(description="用 RelayRax 的外部模型做交叉复审")
    ap.add_argument("--list", action="store_true", help="列出各 provider 可用模型")
    ap.add_argument("--model", help="单个模型 id，如 gemini-4-carbon")
    ap.add_argument("--models", help="逗号分隔的多个模型，交叉验证")
    ap.add_argument("--prompt", help="要问的问题")
    ap.add_argument("--file", help="把文件内容附在 prompt 后面一起发")
    ap.add_argument("--max-chars", type=int, default=60000, help="文件最多附多少字符（默认 60000）")
    ap.add_argument("--max-tokens", type=int, default=4000)
    ap.add_argument("--temperature", type=float, default=0.2)
    ap.add_argument("--out", help="把回答写到这个文件")
    a = ap.parse_args()

    if a.list:
        list_models()
        return 0

    if not a.prompt and not a.file:
        print("  ❌ 至少要给 --prompt 或 --file")
        return 1

    models = []
    if a.models:
        models = [x.strip() for x in a.models.split(",") if x.strip()]
    elif a.model:
        models = [a.model]
    else:
        models = ["gemini-4-carbon"]

    keys = load_keys()
    # 模型 id → key：按前缀猜 provider
    def key_for(model):
        m = model.lower()
        if m.startswith("gemini"):
            return keys.get(PROVIDERS["gemini"][0])
        if m.startswith("claude"):
            return keys.get(PROVIDERS["claude"][0])
        if m.startswith("grok"):
            return keys.get(PROVIDERS["grok"][0])
        if m.startswith("gpt"):
            return keys.get(PROVIDERS["gpt"][0])
        return None

    full = a.prompt or ""
    if a.file:
        if not os.path.isfile(a.file):
            print("  ❌ 找不到 %s" % a.file)
            return 1
        content = io.open(a.file, encoding="utf-8-sig", errors="ignore").read()
        n = len(content)
        if n > a.max_chars:
            content = content[:a.max_chars] + "\n\n…（截断，原文 %d 字符）" % n
        full += "\n\n===== 文件：%s =====\n%s" % (os.path.basename(a.file), content)

    results = []
    for model in models:
        key = key_for(model)
        print("=" * 78)
        print("  模型: %s" % model)
        print("=" * 78)
        if not key:
            print("  ❌ 找不到这个模型的 key")
            results.append((model, False, "no key", {}))
            continue
        ok, content, usage = ask(model, key, full, a.max_tokens, a.temperature)
        print("  %s（prompt %s / completion %s tokens）"
              % ("✅" if ok else "❌",
                 usage.get("prompt_tokens", "?"), usage.get("completion_tokens", "?")))
        print()
        print(content.strip() if ok else content)
        print()
        results.append((model, ok, content, usage))

    if a.out:
        with io.open(a.out, "w", encoding="utf-8", newline="\n") as f:
            for model, ok, content, usage in results:
                f.write("=" * 78 + "\n")
                f.write("模型: %s  %s\n" % (model, "成功" if ok else "失败"))
                f.write("usage: %s\n" % json.dumps(usage, ensure_ascii=False))
                f.write("=" * 78 + "\n\n")
                f.write(content.strip() + "\n\n")
        print("  已写入 %s" % a.out)

    return 0 if all(ok for _, ok, _, _ in results) else 1


if __name__ == "__main__":
    sys.exit(main())

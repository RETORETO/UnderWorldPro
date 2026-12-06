# 运行证据（跨机交换）

这个目录只放**从 `logs/` 挪出来的证据文件**，用途是让「跑全量的那台机器」和「跑验收的那台机器」通过 git 交换验收链需要的事实。

## 为什么需要

验收链是：

```
bash 工具/build-and-test.sh <run-id>     # 跑测试，产出 logs/<run-id>.json + logs/<run-id>.run.json
python 工具/规则契约.py export --run-id <run-id>
python 工具/规则契约.py verify-evidence --run <run-id>
python 工具/规则契约.py check            # 比对：当前输入 vs 证据 inputsDigest、报告 sha256、迁移清单 sha256
```

`check` 认的是**磁盘上的事实**：报告在不在、字节有没有变、输入快照和当前输入是不是同一批。
而 `/logs/` 被 `.gitignore` 整目录忽略（每次运行重新生成，`.txt` 有 54–61MB），两台机器之间传不了。
所以把这些文件收进本目录（`文档/` 不在测试输入快照里，放这儿不会反过来污染指纹）。

## 两台机器的操作

**跑全量的那台**（机器 A）：

```bash
bash 工具/build-and-test.sh full_xxx
bash 工具/运行证据.sh collect full_xxx          # logs/ → 文档/进度与核查/运行证据/full_xxx/
git add "文档/进度与核查/运行证据/full_xxx"
git commit -m "evidence: 运行证据 full_xxx（<commit>）"
git push
```

**验收的那台**（机器 B）：

```bash
git pull
bash 工具/运行证据.sh restore full_xxx          # 本目录 → logs/，并用清单里的 sha256 校验字节
python 工具/规则契约.py export --run-id full_xxx
python 工具/规则契约.py verify-evidence --run full_xxx
python 工具/规则契约.py check
```

`restore` 会拿 `MANIFEST.md` 里的 sha256 逐个核对。不一致就停下来——**不要硬着头皮往下 verify**，
那只会得到一份假结论（`check` 随后会报「报告内容不一致」）。

## 收什么、不收什么

| 文件 | 收 | 说明 |
| --- | --- | --- |
| `logs/<run-id>.json` | ✅ | 套件/用例报告，典型 1–2MB；`verify-evidence` 要读它的内容算覆盖 |
| `logs/<run-id>.run.json` | ✅ | 运行清单：commit、输入快照（2031 个文件）、`complete` 标记、漂移记录 |
| `logs/<run-id>.txt` | ❌ 默认不收 | 54–61MB 控制台日志；只在排查具体用例时用 `collect --with-text` |
| `logs/rule-contracts/<run-id>/` | ✅ 有就收 | 该机已跑过 export/verify 时一并带上，省得另一台重跑 |

## 三条硬约束

1. **必须同一提交**。`check` 会拿证据的输入摘要和当前工作区比；机器 B 拉到不同 commit、或有未提交改动，就一定对不上。
2. **必须同一文件集**。运行清单记的是 2031 个输入文件的内容摘要。两台机器多一个 `.uid`、少一个卡图导入配置，摘要就变。跑之前先 `git status` 确认干净。
3. **别动这些文件的字节**。本目录在 `.gitattributes` 里被标成 `-text`（禁止行尾转换）。
   用编辑器「打开—另存」一下都可能让 `check` 判「报告被重写」，届时只能说这份证据废了、重跑。

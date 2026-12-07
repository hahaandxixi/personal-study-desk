# 个人工作台 · Personal Study Desk

面向 Windows 的本地学习助手。可以浏览知识树、按主题导学、查阅回答对应的原文，以及保存练习和待办。

## 编译运行

需要 Windows 10 或 11 和 .NET Framework 4.8。从仓库根目录运行以下两条命令。

```powershell
.\desktop\build.cmd
.\PersonalWorkbench.exe
```

项目附带一套示例 Markdown，首次打开即可浏览知识树。「设置 → 工作区」可改用自己的本地知识库。

## 在对话里使用

在「设置」里连接支持工具调用的模型。左侧查找历史对话，中央提问，回答下方可展开「查阅过程」和出处。模型按问题选择工具。

长对话会由当前模型整理早期内容，再接上近期原文。摘要随成功的回复保存，原始聊天记录仍可翻阅。启用官方 DeepSeek 的思考模式时，聊天区会实时显示思考文字，完成后可展开回看。

想回顾自己的作答，可以在新对话里问「我上次是怎么解释 @ComponentScan 的？找出原话」。模型可在当前模型的本机聊天记录中检索相关轮次。展开回答下方的出处，点「回到这一轮」即可查看上下文。

- 问「带我学函数极限与连续」，工作台会找出对应知识点。作答后可以接着问，换个对话也能说「继续上次学习」或「复习我的薄弱点」。
- 使用官方 DeepSeek 接口时，涉及现行文档和近期信息的问题可自动搜索、阅读网页。出处区分别标出搜索摘要和网页原文，可点击打开。在消息中说「不要联网」可限定本次只用本地资料。网页工具使用同一账号，按 DeepSeek 的 Search / Fetch 接口计费。
- 有课程题库时，可在知识树清单中登记 `question-bank` 节点。按题号提取题干、选项和参考答案，先作答再批改。节点可用 `courseFiles` 登记相对路径，引用幻灯片页码和 Java 源码行号。
- 「更多」里可以打开学习中心、助手指令和本机工具。「设置」中的 API 密钥由 Windows 凭据管理器保存。

## 本地索引

安装 Python 3.10 或以上版本后，可按需生成本地全文索引。PDF 提取依赖见 `requirements.txt`。

```powershell
python -m pip install -r requirements.txt
python -c "from study_desk.config import Paths; from study_desk.indexer import rebuild; print(rebuild(Paths.local())['excerpt_count'])"
```

索引默认读取 `examples/knowledge` 和项目内的导入目录。可通过 `STUDY_KNOWLEDGE` 指定知识库，通过 `STUDY_MEMORY_HOME` 显式指定其他助手记忆的读取根目录。生成的索引和用户状态适合留在本机。

## 项目结构

- `desktop/` 包含 WPF 界面、模型接入、导学、原文引用和打包脚本。
- `study_desk/` 包含本地资料索引工具。
- `examples/knowledge/` 提供可直接尝试的示例。

源码采用 [MIT 许可证](LICENSE)。本机 MSIX 打包需要 Windows SDK 和自己的签名证书。

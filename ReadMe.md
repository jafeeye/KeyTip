# KeyTip

基於.Net 9 重構的快速鍵顯示軟體，使用WinForms+C# 常駐20MB以內

**顯示畫面**

<img src="img/image-20261220214441590.png" alt="image-20261220214441590" style="zoom:50%;" />



**管理器畫面**

<img src="img/image-20261220214641936.png" alt="image-20261220214641936" style="zoom: 50%;" />



## 專案目錄

```
KeyTip/
├── source/                 # 源代码目录
│   ├── main.cpp              # 主程序入口 & 全局路径管理
│   ├── main.h                # 主头文件 & 全局变量声明
│   ├── function1.cpp         # 文件格式转换功能
│   ├── function1.h           # 功能1头文件
│   ├── function2.cpp         # 交互式路径输入功能
│   ├── function2.h           # 功能2头文件
│   ├── file_path_processing.cpp  # 文件路径处理核心功能
│   ├── file_path_processing.h    # 路径处理头文件
│   ├── ffmpeg_using.cpp     # FFmpeg 功能封装
│   ├── ffmpeg_using.h       # FFmpeg 头文件
│   ├── init.cpp             # 程序初始化
│   ├── init.h               # 初始化头文件
│   ├── animation.cpp        # 控制台动画效果
│   └── animation.h          # 动画头文件
├── bin/                  # 编译输出目录
│   ├── Debug/               # 调试版本
│   └── Release/             # 发布版本
├── publish/                 # 发布文件目录
│   └── main.exe             # 测试过的可执行文件
├── .vscode/                 # VSCode 配置
│   ├── launch.json          # 调试配置
│   └── tasks.json           # 构建任务
├── KeyTip.csproj
├── KeyTip.ico
├── KeyTip.png
├── OverlayForm.cs
├── Program.cs
└── ReadMe.md
```





### 特別感謝

XiaoChao、cheatSheet、、[keymap](https://github.com/cataerogong/keymap)、[MameKeyNote](https://github.com/Mamekokwai/MameKeyNote) 等軟體發想

快速鍵設定軟體：WiseHotKey、HyperKeys、HotkeyP、FlyHotKey、WinExt Key Launcher

![Wise Hotkey](C:\Users\PIN\Desktop\git\KeyTip\img\main.png)

FlyHotKey

![image-20261225131115915](C:\Users\PIN\Desktop\git\KeyTip\img\ReadMe\image-20261225131115915.png)

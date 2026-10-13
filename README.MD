# Netease Lyric

This is another lyrics retrieval plugin for music player MusicBee. It can get **synchronized** lyrics from Netease Cloud Music(网易云音乐, a cloud music service in China).

It can combine the translation to the lyrics if available, like:  
Blalalala(Original)  
Alalalala(Translation)  
is wrapped to: Blalalala/Alalalalala  
etc..

But if you don't want this function you can disable it in plugin settings.

## Usage
To use this plugin, download it from links below:  
For users who is not in China:  
[OneDrive](https://1drv.ms/f/s!AicHZ6DLvCtX6Qp6KQfEppoQtjLG)  
For users who is in China:  
[BaiduYun](https://pan.baidu.com/s/1ZL9dyrAczhPSMvMtvvG5yA?pwd=vede) , passcode: `vede`
Install(via "Add plugin" button) and enable it in the `Plugin` tab in the preferences.  
And adjust the retrieving provider priority of "Netease Cloud Music" in the Tags(2) Tab.  
To use the album-artwork backfill: enable "Embed missing album artwork" in the plugin settings. When a track with no artwork starts playing, the plugin matches it to NetEase/QQ (same matcher as lyrics, `custom10` pin honored) and embeds the catalog's cover (800×800 JPEG; if both Chinese catalogs lack the song, an iTunes fallback at 1200×1200 is used) into the file. Existing artwork is never touched. Note this **modifies the music file**; it is off by default.

## For non-Chinese users 
And this plugin is also useful for people who aren't from China as Netease CloudMusic also has bunch of songs in other languages. You can disable the translation in the plugin settings.

# 网易云音乐歌词

这是MusicBee另一个获取歌词的插件。可以从网易云音乐获取**同步歌词**。  

该插件可以合并歌词翻译（如果有的话）到歌词。例如：  
巴拉巴拉巴拉巴（原句）  
阿啦啦啦啦啦（翻译）  
会被合并为：巴拉巴拉巴拉巴/阿啦啦啦啦啦  

如果不想要这个功能可以在设置里面的插件设置中关闭。
如需自动补齐专辑封面：在插件设置中勾选「Embed missing album artwork（嵌入缺失的专辑封面）」。播放没有封面的歌曲时，插件会用与歌词相同的匹配器（支持 `custom10` 固定）在网易云音乐/QQ 音乐匹配，并把封面（800×800 JPEG；若两个中文曲库都没有该歌曲，则回退到 iTunes 的 1200×1200 封面）直接嵌入歌曲文件。已有封面不会被改动。注意此功能**会修改音乐文件**，默认关闭。

## 使用
从[度盘](https://pan.baidu.com/s/1ZL9dyrAczhPSMvMtvvG5yA?pwd=vede)下载（提取码 `vede`），并在首选项的 `插件` 中安装（“添加插件”按钮）、启用插件，在 `标签 (2)` 标签页调整歌词的提供者优先级。

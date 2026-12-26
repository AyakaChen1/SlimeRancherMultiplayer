# Slime Rancher Duo 08 · Steam 双人联机

本分支基于 [Crunchik 的 0.9.30 版](https://github.com/Crunchik/SlimeRancherMultiplayer/tree/83f6bfad8462750efde758d161090c7b491dc005) 开发，适用于 Windows 上的《Slime Rancher》一代。两人请使用同一份 08 构建（协议 `srmp/25`）。下方原项目的 0.9.30 下载链接指向上游版本，与 08 无法混连。

在 Windows PowerShell 中，用已安装 SRML 的游戏目录和 [SRML 0.2.1c 安装包](https://github.com/SlimeRancherModding/SRML/releases) 构建。将示例路径换成本机路径。

```powershell
.\Test.ps1
.\Build-Duo.ps1 -GamePath 'C:\Games\Slime Rancher' -LoaderZip '.\SRMLInstaller_0.2.1c.zip'
```

运行 `dist\SlimeRancher-Duo.exe`。房主按 F8 建房并载入牧场，好友接受 Steam 邀请后按 F8 选择 Join ranch。升级前建议备份 `%LOCALAPPDATA%\SlimeRancherDuo\multiplayer-profile`。两人前往不同地图组时仍需先会合，跨网络 Steam 联机待实玩验证。

**Duo 08 is a source build for Windows and Steam.** Both players need the same build. The original upstream release linked below uses a different protocol.

---

# Slime Rancher Multiplayer

Кооперативный мод для первой **Slime Rancher** в Steam под Windows. Играйте с друзьями на общем ранчо через Steam.

**[Скачать 0.9.30 для Windows](https://github.com/Crunchik/SlimeRancherMultiplayer/releases/download/v0.9.30/SlimeRancherMultiplayer-0.9.30.exe)** · [Изменения и SHA-256](https://github.com/Crunchik/SlimeRancherMultiplayer/releases/tag/v0.9.30) · [Все версии](https://github.com/Crunchik/SlimeRancherMultiplayer/releases)

Для совместной игры обоим нужен EXE версии 0.9.30 и одинаковый набор модов. Статистика соединения доступна в **F8 → Настройки → Показать статистику**.

![Главное окно лаунчера Slime Rancher Multiplayer](Documentation/images/launcher-0.9.9-rounded.png)

## Как начать играть вдвоём

1. Установите оригинальную Slime Rancher в Steam. Оба игрока запускают одинаковую версию EXE с одинаковым набором дополнительных модов.
2. В лаунчере нажмите **Играть**. В игре хост открывает **F8**, создаёт лобби и загружает ранчо.
3. Друг принимает приглашение в Steam или находит лобби через **F8**, затем нажимает **Войти на ранчо**.

## Обновления и сохранения

Лаунчер проверяет обновления при запуске. Когда выйдет новая версия, кнопка **Обновить** скачает и запустит её. Для перехода с 0.9.6 скачайте новый EXE со страницы релиза. [GitHub Releases](https://github.com/Crunchik/SlimeRancherMultiplayer/releases)

Профиль мультиплеера хранится отдельно от одиночных сохранений. Резервную копию можно создать на вкладке **Сохранения**. Храните файлы `.sav` и `.mod` вместе.

## Документация

- [Возможности, ограничения и сборка](README.ru.md)
- [English guide](README.en.md)
- [Журнал проверок](Documentation/Progress.md)

Мод находится в разработке. Его архивы содержат собственный код мода и лаунчер. Для запуска используется ваша установленная копия игры.

## Два окна на одном ПК

В F8 выберите **Два окна на одном ПК**. В первом окне нажмите **Создать по IP**, во втором — **Подключиться по IP**, затем **Войти на ранчо**. Режим использует адрес `127.0.0.1:4333`.

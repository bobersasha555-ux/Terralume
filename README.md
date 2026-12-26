# TerraLume Browser

Быстрый настольный браузер для Windows на **C# (.NET Framework 4.8) + Microsoft Edge WebView2**.

## Возможности
- Встроенный поиск с режимами **Вкладки** (`Все · Картинки · Видео · Покупки`) и **Ячейки**
- Расширенный **«Обзор от ИИ»** + карточка **Википедии** справа (официальные редиректы, строгая проверка релевантности)
- Сохранение любых изображений в **JPG** (в просмотре поиска и через ПКМ на сайтах, включая WebP/AVIF)
- Встроенный обход **ProxyGenerator** по одной кнопке
- Профили, **«Настройки аккаунта»** (имя, `@username`, фото, звук), чаты и уведомления
- Кастомизация: **Default (системная тема Windows)**, 20 готовых тем и свои темы
- Полноэкранный режим (`F11`), мини-плеер, один экземпляр окна при повторном запуске, автообновление через GitHub Releases

## Сборка локально

### Visual Studio / MSBuild
Открой `TerraLume.sln` и выбери конфигурацию **Release | x64**.

### PowerShell (как в релизах)
```powershell
powershell -ExecutionPolicy Bypass -File .\build_release.ps1 -Version "0.1.5" -Notes "Описание обновления"
```
Скрипт соберёт `TerraLume.exe`, `TerraLumeSetup.exe` и `version.json` с SHA-256.

## Автоматический релиз на GitHub
В репозитории настроен workflow `.github/workflows/release.yml`:
- Зайди в **Actions → Release TerraLume → Run workflow**, впиши номер версии и описание — GitHub сам соберёт exe, установщик и `version.json` и опубликует Latest Release.
- Либо запушь git-тег `v0.1.6` — релиз соберётся и опубликуется автоматически.

IsoInstaller — установка Linux (или другой ОС) из ISO без флешки
===========================================================

Что внутри:
- Program.cs        — ВЕСЬ код приложения одним файлом (UI + логика)
- IsoInstaller.csproj
- app.manifest      — требует запуск от Администратора
- FodyWeavers.xml   — для сборки в один .exe (Costura.Fody)

Требования:
- Windows 7 / 8 / 8.1 / 10 / 11
- .NET Framework 4.5 (на Windows 8+ уже есть; на Win7 обычно тоже есть)
- Права администратора
- Visual Studio 2019/2022 или .NET SDK (для сборки)

Как скомпилировать (вариант 1 — Visual Studio, самый простой):
1. Откройте папку IsoInstaller в Visual Studio (или откройте .csproj).
2. Visual Studio сама восстановит NuGet-пакеты.
3. Выберите конфигурацию Release.
4. Нажмите Build -> Build Solution.
5. Готовый exe будет в bin\Release\net45\IsoInstaller.exe
   (Costura.Fody упакует DLL DiscUtils внутрь exe — получится один файл).

Как скомпилировать (вариант 2 — командная строка .NET SDK):
1. Установите .NET SDK (6/8 подойдёт для сборки, целевая платформа всё равно net45).
2. В папке проекта выполните:
   dotnet restore
   dotnet build -c Release
3. exe: bin\Release\net45\IsoInstaller.exe

Если Costura/Fody не сработал и exe требует DLL рядом:
- Вариант А: просто возьмите всю папку bin\Release\net45\ (exe + dll) — это тоже рабочий вариант.
- Вариант Б (один exe через ILRepack):
  1) Установите: dotnet tool install -g dotnet-ilrepack
  2) После сборки выполните:
     ilrepack /out:IsoInstaller_single.exe /target:winexe /targetplatform:v4 ^
       bin\Release\net45\IsoInstaller.exe ^
       bin\Release\net45\DiscUtils.*.dll
  (на Linux/macOS замените ^ на \)

NuGet-пакеты (подтягиваются автоматически):
- DiscUtils.Iso9660 (0.16.13)
- DiscUtils.Udf (0.16.13)
- DiscUtils.Core (0.16.13)
- DiscUtils.Streams (0.16.13)
- Costura.Fody (3.3.3) + Fody (4.2.1) — для упаковки в один exe

Как это работает (под капотом):
1. ISO открывается через DiscUtils (без монтирования Windows) — работает на Win7.
2. Проверяется загрузочность: El Torito, EFI\BOOT\*.efi, isolinux/grub, vmlinuz/initrd.
3. diskpart (скрыто) сжимает выбранный раздел на (размер ISO + 500 MB) и создаёт
   новый FAT32-раздел с меткой ISOBOOT, временная буква Z:.
4. Файлы из ISO распаковываются на Z: с прогрессом.
5. Загрузчик:
   - UEFI: создаётся запись BCD (osloader) на \EFI\BOOT\BOOTX64.EFI (или найденный .efi).
   - BIOS (Legacy): создаётся menu.lst; если рядом с exe есть grldr и grldr.mbr (Grub4Dos),
     они копируются и добавляется BCD bootsector-запись. Windows Boot Manager сам Linux
     напрямую не грузит, поэтому для BIOS нужен Grub4Dos.
6. Буква Z: убирается.
7. При ошибке — откат: удаляется BCD-запись и временный раздел (только если он с меткой ISOBOOT).

Безопасность:
- Требует права администратора.
- Не форматирует C: и вообще не форматирует исходный раздел (только shrink).
- Проверяет свободное место до начала.
- Перед операцией с системным разделом запрашивает подтверждение.
- При ошибке делает откат.

ВАЖНО:
- Операция изменяет разделы диска и загрузчик. Делайте резервную копию.
- Сначала протестируйте на виртуальной машине.
- Для BIOS-режима скачайте Grub4Dos и положите grldr и grldr.mbr рядом с exe.
- Для Alpine Linux в UEFI обычно достаточно BOOTX64.EFI из ISO (автоматически).

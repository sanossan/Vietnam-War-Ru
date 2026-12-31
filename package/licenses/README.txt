Vietnam War RU · Лицензии и исходный код
Copyright (c) 2026 sanossan

Код и перевод русификатора распространяются по MIT в пределах прав автора.
См. LICENSE и ознакомительный перевод LICENSE.ru.md. Права на материалы
Vietnam War принадлежат их правообладателям. Проект неофициальный.

Сторонние компоненты сохраняют собственные условия. Перед установкой,
использованием или распространением компонентов Microsoft .NET для Windows
ознакомьтесь с Microsoft.NET-Library.txt. Устанавливая, используя или
распространяя эти компоненты, вы соглашаетесь соблюдать применимые к ним
условия Microsoft. Если вы не согласны, не устанавливайте и не используйте
пакет и не распространяйте эти компоненты.

Библиотеки GNU LGPL
------------------
В подпапке sources находятся полные архивы исходников с файлами сборки.
Архивы не нужно распаковывать для игры. В каждой библиотеке сохранены
уведомления авторов. Эти библиотеки поставляются без гарантий.

* BepInEx 6.0.0-pre.2 (сборка 6.0.0-be.697), BepInEx Team, 2020–2022.
  BepInEx.Core, Preloader.Core, Unity.Common, Unity.IL2CPP.
  LGPL 2.1, см. BepInEx-LGPL-2.1.txt и уведомление в конце этого файла.
  sources/BepInEx.zip, BepInEx.sln, build.ps1.
  https://github.com/BepInEx/BepInEx/tree/53625800b86f6c68751445248260edf0b27a71c2

* UnityDoorstop 4.3.0 (winhttp.dll), NeighTools и участники проекта.
  LGPL 2.1, см. UnityDoorstop-LGPL-2.1.txt.
  sources/UnityDoorstop.zip, xmake.lua, build.ps1.
  https://github.com/NeighTools/UnityDoorstop/tree/d061d7eabe9fc36140e7239955515801e2b9db12

* Il2CppInterop 1.4.6-ci.426, knah, BepInEx и участники проекта.
  Common, Generator, HarmonySupport, Runtime.
  LGPL 3.0, см. Il2CppInterop-LGPL-3.0.txt и Il2CppInterop-GPL-3.0.txt.
  sources/Il2CppInterop.zip, Il2CppInterop.sln, build.cake, build.ps1.
  https://github.com/BepInEx/Il2CppInterop/tree/56bf1dadede34de71f5a8f5812e7063ff553c90b

DLL этих библиотек поставляются без изменений. Настроены файлы
doorstop_config.ini и BepInEx/config/BepInEx.cfg. В ручной установке перед
BepInEx запускается VietnamWar.Manual.dll. Можно заменить библиотеки
совместимыми изменёнными версиями и исследовать работу русификатора
для отладки таких изменений. При закрытой игре замените winhttp.dll
в папке игры или соответствующие DLL в BepInEx/core. Сохраните исходные
файлы для восстановления перед обновлением через установщик, который
проверяет их контрольные суммы. Изменённые библиотеки можно использовать
и при ручной установке без манифеста.

Другие компоненты загрузчика
----------------------------
Тексты лицензий, сведения об авторах и адреса исходников приведены
в ThirdPartyNotices.txt. Для Apache 2.0 см. также Apache-2.0.txt.

* AsmResolver 5.5.0 (включая DotNet, PE, PE.File) — MIT.
* AssetRipper.CIL 1.0.0 и AssetRipper.Primitives 3.1.3 — MIT.
* HarmonyX 2.10.2 (0Harmony.dll) — MIT, TypeNameHelper — Apache 2.0.
* Cpp2IL.Core, LibCpp2IL, WasmDisassembler 2022.1.0-development.972
  и StableNameDotNet 0.1.0-development.972 — MIT, mini-leb128 — 0BSD.
* Disarm 2022.1.0-master.26 — MIT.
* Dobby 1.0.5 — Apache 2.0, уведомления V8 — BSD.
* AssetRipper.Gee.External.Capstone 2.3.1 — MIT. Включено уведомление
  Capstone (BSD). Отдельная нативная библиотека Capstone не поставляется.
* Iced 1.21.0 — MIT.
* Mono.Cecil 0.11.4 (включая Mdb, Pdb, Rocks) — MIT.
* MonoMod.RuntimeDetour и MonoMod.Utils 22.05.01.01 — MIT.
* SemanticVersioning 2.0.2 — MIT.

.NET для Windows x64
--------------------
В папке dotnet находится среда .NET 6.0.7 из комплекта BepInEx.
Для coreclr.dll и Microsoft.DiaSymReader.Native.amd64.dll действуют
условия Microsoft.NET-Library.txt. Для остальных файлов среды см. MIT
в ThirdPartyNotices.txt, Microsoft.NET-Runtime-Notices.txt и
Microsoft.NET-Windows-Notices.txt. Для MsQuic 1.7.0 см. также MsQuic-Notices.txt.
https://github.com/dotnet/core/blob/main/license-information-windows.md
https://github.com/BepInEx/dotnet-runtime/releases/tag/6.0.7

Microsoft.Bcl.AsyncInterfaces, Microsoft.Extensions.DependencyInjection,
DependencyInjection.Abstractions, Logging, Logging.Abstractions, Options
и Primitives версии 6.0.0 — MIT, см. ThirdPartyNotices.txt и
Microsoft.NET-Libraries-Notices.txt.

Файлы UnityEngine*.dll берутся из установленной копии игры на компьютере
игрока. Они не входят в дистрибутив русификатора.

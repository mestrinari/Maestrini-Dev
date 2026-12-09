[Setup]
AppId={{7D3E6B4F-9C8A-4E21-B5F0-1A4D8E2C6B91}
AppName=Maestrini Dev
AppVersion=1.0.0
PrivilegesRequired=admin
DefaultDirName={autopf}\Maestrini Dev
DefaultGroupName=Maestrini Dev
OutputDir=installer_output
OutputBaseFilename=MaestriniDevSetup
Compression=lzma
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\MaestriniDev.SingleInstance
CloseApplications=yes
UninstallDisplayIcon={app}\Maestrini Dev.exe
SetupIconFile=assets\icon2.ico
ChangesAssociations=yes

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na Área de Trabalho"; GroupDescription: "Atalhos adicionais:"; Flags: unchecked
Name: "registerassoc"; Description: "Registrar arquivos de texto, código e imagens (Abrir com / Aplicativos Padrão)"; GroupDescription: "Integração com o Windows:"
Name: "contextmenu"; Description: "Adicionar 'Editar no Maestrini Dev' ao menu de contexto"; GroupDescription: "Integração com o Windows:"
Name: "autostart"; Description: "Iniciar em segundo plano com o Windows"; GroupDescription: "Integração com o Windows:"; Flags: unchecked

[Files]
; Copia todos os arquivos da pasta gerada no dotnet publish
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,createdump.exe"

[Icons]
Name: "{group}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"
Name: "{group}\Desinstalar Maestrini Dev"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"; Tasks: desktopicon

[Registry]
; ProgIDs do Maestrini Dev
Root: HKA; Subkey: "Software\Classes\MaestriniDev.TextFile"; ValueType: string; ValueName: ""; ValueData: "Documento de Texto / Código (Maestrini Dev)"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.TextFile\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.TextFile\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-text ""%1"""; Tasks: registerassoc

Root: HKA; Subkey: "Software\Classes\MaestriniDev.TaskNote"; ValueType: string; ValueName: ""; ValueData: "Nota de Tarefa Maestrini"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.TaskNote\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.TaskNote\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-tasknote ""%1"""; Tasks: registerassoc

Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageFile"; ValueType: string; ValueName: ""; ValueData: "Imagem (Maestrini Dev)"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageFile\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageFile\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-image ""%1"""; Tasks: registerassoc

Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageProject"; ValueType: string; ValueName: ""; ValueData: "Projeto de Imagem Maestrini"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageProject\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.ImageProject\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-image-project ""%1"""; Tasks: registerassoc

; Extensões proprietárias associadas diretamente
Root: HKA; Subkey: "Software\Classes\.manote"; ValueType: string; ValueName: ""; ValueData: "MaestriniDev.TaskNote"; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.maimage"; ValueType: string; ValueName: ""; ValueData: "MaestriniDev.ImageProject"; Flags: uninsdeletevalue; Tasks: registerassoc

; OpenWithProgids (Abrir com) — Texto / Código
Root: HKA; Subkey: "Software\Classes\.txt\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.rtf\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.json\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.cs\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.js\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.jsx\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.ts\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.tsx\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.css\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.log\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.xml\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.yaml\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.yml\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TextFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.manote\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.TaskNote"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc

; OpenWithProgids (Abrir com) — Imagens / Projeto
Root: HKA; Subkey: "Software\Classes\.png\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.jpg\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.jpeg\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.bmp\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.gif\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.tif\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.tiff\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.webp\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageFile"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.maimage\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.ImageProject"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc

; Applications\Maestrini Dev.exe
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Maestrini Dev"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" ""%1"""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".txt"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".md"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".rtf"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".json"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".cs"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".js"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".jsx"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".ts"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".tsx"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".css"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".log"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".xml"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".yaml"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".yml"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".manote"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".png"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".jpg"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".jpeg"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".bmp"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".gif"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".tif"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".tiff"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".webp"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".maimage"; ValueData: ""; Tasks: registerassoc

; Capabilities e RegisteredApplications (Aplicativos Padrão)
Root: HKA; Subkey: "Software\MaestriniDev"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Maestrini Dev"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Editor de notas, código, imagens e captura de tela."; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".txt"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rtf"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".json"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cs"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".js"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jsx"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ts"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tsx"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".css"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".log"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".xml"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".yaml"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".yml"; ValueData: "MaestriniDev.TextFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".manote"; ValueData: "MaestriniDev.TaskNote"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".png"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpg"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpeg"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bmp"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".gif"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tif"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tiff"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".webp"; ValueData: "MaestriniDev.ImageFile"; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".maimage"; ValueData: "MaestriniDev.ImageProject"; Tasks: registerassoc
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Maestrini Dev"; ValueData: "Software\MaestriniDev\Capabilities"; Flags: uninsdeletevalue; Tasks: registerassoc

; Menu de contexto clássico
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit"; ValueType: string; ValueName: ""; ValueData: "Editar no Maestrini Dev"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-text ""%1"""; Tasks: contextmenu

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit"; ValueType: string; ValueName: ""; ValueData: "Editar imagem no Maestrini Dev"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\Maestrini Dev.exe"",0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-image ""%1"""; Tasks: contextmenu

; Inicialização automática em segundo plano
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Maestrini Dev"; ValueData: """{app}\Maestrini Dev.exe"" --background"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\Maestrini Dev.exe"; Description: "Iniciar Maestrini Dev agora"; Flags: nowait postinstall skipifsilent runasoriginaluser

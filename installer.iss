#ifndef EngineOutputName
  #define EngineOutputName "MaestriniDevSetup"
#endif
#ifndef PublishSource
  #define PublishSource "publish"
#endif
#ifndef VCRedistSource
  #error Compile com Build-Installer.ps1 para incluir o redistribuível Visual C++ x64 verificado.
#endif
#define VCRedistVersion GetVersionNumbersString(VCRedistSource)

[Setup]
AppId={{7D3E6B4F-9C8A-4E21-B5F0-1A4D8E2C6B91}
AppName=Maestrini Dev
AppVersion=1.0.0
PrivilegesRequired=admin
DefaultDirName={autopf}\Maestrini Dev
DefaultGroupName=Maestrini Dev
OutputDir=installer_output
OutputBaseFilename={#EngineOutputName}
Compression=lzma
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\MaestriniDev.SingleInstance
UsePreviousTasks=no
AllowCancelDuringInstall=no
CloseApplications=no
RestartApplications=no
Uninstallable=yes
SetupLogging=yes
UninstallDisplayIcon={app}\Maestrini Dev.exe
SetupIconFile=assets\icon2.ico
ChangesAssociations=yes

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na Área de Trabalho (o Panda vive perdendo o caminho)"; GroupDescription: "Atalhos para o camarim:"; Flags: unchecked
Name: "registerassoc"; Description: "Registrar arquivos de texto, código, imagens e karaokê .panda (Abrir com o Panda)"; GroupDescription: "Ensaio com o Windows:"
Name: "contextmenu"; Description: "Adicionar 'Editar no Maestrini Dev' ao menu de contexto (riff com botão direito)"; GroupDescription: "Ensaio com o Windows:"
Name: "autostart"; Description: "Iniciar em segundo plano com o Windows (Panda de plantão)"; GroupDescription: "Ensaio com o Windows:"; Flags: unchecked

[Files]
Source: "{#VCRedistSource}"; DestName: "vc_redist.x64.exe"; Flags: dontcopy
; Copia todos os arquivos da pasta gerada no dotnet publish
Source: "{#PublishSource}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,createdump.exe"

[Icons]
Name: "{group}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"
Name: "{group}\Desinstalar Maestrini Dev"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "Software\Classes\MaestriniDev.KaraokePackage"; ValueType: string; ValueName: ""; ValueData: "Pacote de karaoke Panda"; Flags: uninsdeletekey; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.KaraokePackage\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\assets\Cantando.ico"",0"; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\MaestriniDev.KaraokePackage\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\Maestrini Dev.exe"" --open-karaoke ""%1"""; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.panda"; ValueType: string; ValueName: ""; ValueData: "MaestriniDev.KaraokePackage"; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\.panda\OpenWithProgids"; ValueType: string; ValueName: "MaestriniDev.KaraokePackage"; ValueData: ""; Flags: uninsdeletevalue; Tasks: registerassoc
Root: HKA; Subkey: "Software\Classes\Applications\Maestrini Dev.exe\SupportedTypes"; ValueType: string; ValueName: ".panda"; ValueData: ""; Tasks: registerassoc
Root: HKA; Subkey: "Software\MaestriniDev\Capabilities\FileAssociations"; ValueType: string; ValueName: ".panda"; ValueData: "MaestriniDev.KaraokePackage"; Tasks: registerassoc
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
Filename: "{app}\Maestrini Dev.exe"; Description: "Iniciar Maestrini Dev agora (solta o riff!)"; Flags: nowait postinstall skipifsilent

[Code]
var
  ProgressFilePath: string;
  ProgressSequence: Integer;

function EscapeJsonString(const S: string): string;
begin
  Result := S;
  StringChangeEx(Result, '\', '\\', True);
  StringChangeEx(Result, '"', '\"', True);
  StringChangeEx(Result, #13, ' ', True);
  StringChangeEx(Result, #10, ' ', True);
end;

procedure WriteProgressEvent(const EventType, Phase: string; const CurrentVal, MaxVal: Integer; const Msg: string);
var
  Line: string;
  Lines: TArrayOfString;
begin
  if ProgressFilePath = '' then
    Exit;

  ProgressSequence := ProgressSequence + 1;
  Line :=
    '{"schemaVersion":1' +
    ',"sequence":' + IntToStr(ProgressSequence) +
    ',"type":"' + EscapeJsonString(EventType) + '"' +
    ',"phase":"' + EscapeJsonString(Phase) + '"' +
    ',"current":' + IntToStr(CurrentVal) +
    ',"maximum":' + IntToStr(MaxVal) +
    ',"message":"' + EscapeJsonString(Msg) + '"}';

  SetArrayLength(Lines, 1);
  Lines[0] := Line;
  if not SaveStringsToUTF8FileWithoutBOM(ProgressFilePath, Lines, True) then
    Log('Falha ao gravar evento de progresso.');
end;

function InitializeSetup(): Boolean;
begin
  ProgressFilePath := ExpandConstant('{param:PROGRESSFILE|}');
  ProgressSequence := 0;
  if ProgressFilePath <> '' then
  begin
    ForceDirectories(ExtractFileDir(ProgressFilePath));
    WriteProgressEvent('phaseChanged', 'initializing', 0, 100, 'Acordei! Ligando o motor Inno e afinando a guitarra.');
  end;
  Result := True;
end;

function RuntimeAtual(const Nome: String; VersaoNecessaria: Int64): Boolean;
var
  Versao: Int64;
begin
  Result := GetPackedVersion(ExpandConstant('{sys}\') + Nome, Versao) and
    (ComparePackedVersion(Versao, VersaoNecessaria) >= 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Necessaria: Int64;
  Codigo: Integer;
begin
  Result := '';
  if StrToVersion('{#VCRedistVersion}', Necessaria) and RuntimeAtual('msvcp140.dll', Necessaria) and
    RuntimeAtual('msvcp140_1.dll', Necessaria) and RuntimeAtual('vcruntime140.dll', Necessaria) and
    RuntimeAtual('vcruntime140_1.dll', Necessaria) then
  begin
    Log('Visual C++ x64 compatível com o ONNX Runtime já disponível.');
    Exit;
  end;

  ExtractTemporaryFile('vc_redist.x64.exe');
  if not Exec(ExpandConstant('{tmp}\vc_redist.x64.exe'), '/install /quiet /norestart',
    ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Codigo) then
    Result := 'Não foi possível iniciar o redistribuível Visual C++ x64 (' + IntToStr(Codigo) + ').'
  else if (Codigo = 3010) or (Codigo = 1641) then
  begin
    NeedsRestart := True;
    Result := 'Reinicie o Windows para concluir o Visual C++ x64 e execute o instalador do Panda novamente.';
  end
  else if Codigo <> 0 then
    Result := 'Falha ao instalar o Visual C++ x64 (' + IntToStr(Codigo) + ').';

  Log('Redistribuível Visual C++ x64, código ' + IntToStr(Codigo));
end;

procedure CleanupUnselectedTasks();
begin
  if not WizardIsTaskSelected('contextmenu') then
  begin
    RegDeleteKeyIncludingSubkeys(HKA, 'Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit');
    RegDeleteKeyIncludingSubkeys(HKA, 'Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit');
  end;

  if not WizardIsTaskSelected('autostart') then
  begin
    RegDeleteValue(HKA, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Maestrini Dev');
  end;

  if not WizardIsTaskSelected('desktopicon') then
  begin
    DeleteFile(ExpandConstant('{autodesktop}\Maestrini Dev.lnk'));
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    WriteProgressEvent('phaseChanged', 'install', 0, 100, 'Montando minha toca digital. O amplificador fica longe do servidor.');
  end
  else if CurStep = ssPostInstall then
  begin
    CleanupUnselectedTasks();
    WriteProgressEvent('phaseChanged', 'postinstall', 100, 100, 'Configurando atalhos e registros. Quem deixou os cabos embolados?');
  end
  else if CurStep = ssDone then
  begin
    WriteProgressEvent('engineCompleted', 'done', 100, 100, 'Motor concluiu o show! Nenhum solo de guitarra foi necessário.');
  end;
end;

function PandaProgressMessage(CurProgress, MaxProgress: Integer): string;
var
  Percent: Integer;
begin
  if MaxProgress <= 0 then
  begin
    Result := 'Preparando os arquivos. Cadê minha palheta?';
    Exit;
  end;

  Percent := Trunc((CurProgress / MaxProgress) * 100);
  if Percent < 15 then
    Result := 'Descarregando os arquivos. Tropecei no cabo, mas estou de pé.'
  else if Percent < 30 then
    Result := 'Copiando arquivos em ritmo de heavy metal. Bumbo duplo ativado!'
  else if Percent < 45 then
    Result := 'Organizando as DLLs. Cada uma no seu pedal, por favor.'
  else if Percent < 60 then
    Result := 'Metade do riff! O Panda está trabalhando, não dormindo.'
  else if Percent < 75 then
    Result := 'Mais arquivos chegando. Nem meu backlog tem tanta coisa.'
  else if Percent < 90 then
    Result := 'Reta final da cópia. Segura esse solo de guitarra!'
  else if Percent < 100 then
    Result := 'Quase lá! Procurando a última palheta no meio dos arquivos.'
  else
    Result := 'Etapa de arquivos concluída. Ainda falta conferir o palco.';
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  WriteProgressEvent('progress', 'install', CurProgress, MaxProgress,
    PandaProgressMessage(CurProgress, MaxProgress));
end;

procedure DeinitializeSetup();
begin
  WriteProgressEvent('deinitialized', 'cleanup', 0, 0,
    'Encerrando o motor. Panda guardando a guitarra e procurando o café.');
end;

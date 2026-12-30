# PBSLoader

Modloader para o Proton Bus Simulator Urbano clássico. O repositório tem estas coisas:

- o instalador (`PbsuLoader.exe`), que instala o [MelonLoader](https://github.com/LavaGang/MelonLoader) na versão
  testada, instala e atualiza os mods do catálogo e se atualiza sozinho;
- a PBSLoaderCommonUtils, base que todos os mods do catálogo usam: atalhos sem conflito com o jogo, um dono só para o cursor,
  metadados do veículo e simulação de ar comprimido. É também o SDK dos mods (veja [PBSLoaderCommonUtils/README.md](PBSLoaderCommonUtils/README.md)
  e [PBSLoaderCommonUtils/SDK.md](PBSLoaderCommonUtils/SDK.md));
- a PBSLoaderCommonInterface, a interface comum: menus e telas redesenhados, o menu de mods com as opções e os atalhos de
  cada um, os avisos do veículo e o painel de condução (veja [PBSLoaderCommonInterface/README.md](PBSLoaderCommonInterface/README.md));
- o PBSLoaderCommonFailuresSimulation, mod de falhas do veículo: as peças gastam com a rodagem, podem quebrar e são
  medidas e trocadas a pé. Vem desligado; o jogador liga na tela de linha, quem abre a sala P2P liga ao criá-la e o dono de
  servidor dedicado liga no `servidor.toml`;
- o [catalogo.json](catalogo.json), a lista de mods que o instalador oferece. Cada mod fica no repositório do próprio
  autor e entra no catálogo por pull request.

## Para quem joga

1. Baixe o `PbsuLoader.exe` do [release mais novo do launcher](https://github.com/Sebola3461/pbsu-loader/releases) e abra.
2. Escolha a pasta e clique em **Instalar**. O launcher baixa o Proton Bus Simulator (uns 5 GB), confere o arquivo e põe o
   MelonLoader e os mods obrigatórios. Se a internet cair, ele continua de onde parou. Quem já tem o jogo clica em
   **Já tenho o jogo instalado** e aponta a pasta.
3. Clique em **Jogar**. Na primeira abertura, o MelonLoader leva alguns minutos preparando os arquivos.

O PBSLoader é um projeto de fãs, sem ligação com a MEP.

O launcher deixa na área de trabalho o atalho **PBSLoader**, que atualiza o launcher e os mods obrigatórios e abre o jogo. Quem
já usava o PBSLoader clica uma vez em **Criar atalho na área de trabalho**. Sem internet, ou se a atualização falhar, o jogo
abre com o que já está instalado. Se uma versão nova der problema, **Voltar à versão anterior**
desfaz a última atualização, e ela não entra de novo sozinha. Um mod que você trocou à mão também fica como está, até você
clicar em **Atualizar tudo**.

**Escolher mods** liga e desliga os mods opcionais que você já tem. Um mod desligado continua na pasta `Mods`, com
`.disabled` no fim do nome.

### Modo avançado

O link **Modo avançado** abre a lista completa do catálogo. Marque os mods que você quer e clique em **Aplicar**; se você
desmarcar um mod e aplicar, ele é removido. É aqui também que os mods opcionais são atualizados. Feche o jogo antes: com ele aberto, as DLLs estão em uso e não dá para trocá-las.
Quem quiser os pré-lançamentos dos mods marca *Incluir versões de teste*.

Também dá para rodar sem janela: `PbsuLoader.exe --silencioso ["pasta do jogo"] [--beta] [--dev]` deixa o MelonLoader na versão
certa, instala a PBSLoaderCommonUtils e a PBSLoaderCommonInterface e atualiza o que já está instalado. O log fica em `UserData/pbsu-loader/instalador.log`.

**Desinstalar tudo...** remove os mods do catálogo e o MelonLoader. As configurações (`UserData`) e os mods que você pôs
à mão continuam lá. O instalador só apaga o que ele mesmo instalou: a lista, com o SHA-256 de cada arquivo, está em
`UserData/pbsu-loader/instalado.json`. Um arquivo que você trocou à mão aparece como *Diferente do release*.

### Instalar a partir do site

Cada mod da comunidade tem, na página dele no site, um botão **Instalar pelo loader** que abre o link
`pbsloader://mod/<id>`. O instalador registra o protocolo `pbsloader://` ao abrir (HKCU, sem administração) e,
quando é chamado por ele, abre com o mod — e as dependências — já marcado: é só conferir e clicar em **Aplicar**.

Os mods da comunidade vêm do catálogo do site (`community-catalog.json` do pbs-loader-catalogo), junto com os mods
de infraestrutura do [catalogo.json](catalogo.json). Plugin entra como `.dll` pelo GitHub; ônibus, mapa e outros
tipos entram como `.zip`. Origem externa (link direto) só aceita https: como ela não publica SHA-256, o hash
calculado na primeira instalação passa a ser a referência, e o instalador avisa se o arquivo mudar fora dele.

### Avisos do Windows

O `PbsuLoader.exe` não tem assinatura digital, então o SmartScreen pode mostrar "O Windows protegeu o computador". Para
abrir mesmo assim, clique em **Mais informações** e depois em **Executar assim mesmo**. O código é aberto, e o SHA-256 do
arquivo aparece na página do release, para você conferir se o seu é o original. Alguns antivírus também acusam o
`version.dll` do MelonLoader, que é por onde ele entra no jogo. É um falso positivo conhecido do MelonLoader.

## Para quem faz mods: entrar no catálogo

1. Publique a DLL do mod como asset de um Release no GitHub. A tag é um prefixo seguido da versão, como `v1.2.0` ou
   `MeuMod-v1.2.0`; com prefixos, vários mods podem dividir um repositório. O asset pode ser uma `.dll`, que vai para a
   pasta `Mods`, ou um `.zip`, que é extraído na pasta do jogo. Use o zip para mods com `UserLibs`, `UserData` ou mais
   de uma DLL. Nenhum caminho dentro do zip pode sair da pasta do jogo.
2. Abra um pull request acrescentando o mod em `mods` no [catalogo.json](catalogo.json):

```json
{
  "id": "MeuMod",
  "nome": "Meu Mod",
  "autor": "seu nome",
  "descricao": "Uma frase sobre o que o mod faz.",
  "estado": "experimental",
  "repo": "usuario/repositorio",
  "tag": "MeuMod-v",
  "arquivo": "MeuMod.dll",
  "dependencias": ["PBSLoaderCommonUtils"],
  "versoesDoJogo": ["307"]
}
```

| Campo | |
|---|---|
| `id` | Nome único, igual ao do `MelonInfo` do mod. |
| `estado` | `estável`, `testado` ou `experimental`, com o mesmo sentido do repositório de mods. |
| `tag` | Prefixo da tag. O resto da tag é a versão. Padrão: `v`. |
| `dependencias` | `id`s de outros mods do catálogo. Quem marca o mod no instalador leva as dependências junto. |
| `versoesDoJogo` | Versões do jogo em que o mod foi testado (nomes de `jogo.versoes`). Em outra versão, o instalador avisa. |
| `padrao` | `true` deixa o mod marcado na primeira instalação. |
| `obrigatorio` | Reservado à PBSLoaderCommonUtils e à PBSLoaderCommonInterface. |
| `pagina` | Link mostrado no instalador. Padrão: o repositório. |

O instalador baixa sempre o release mais novo cuja tag comece pelo prefixo, e confere o SHA-256 que o GitHub publica
para cada asset. Pré-lançamentos só aparecem para quem marcou *versões de teste*.

Para testar a sua entrada antes do pull request, aponte o instalador para uma cópia local:
`set PBSU_CATALOGO=C:\caminho\catalogo.json` e abra o `PbsuLoader.exe` no mesmo prompt.

### Scripts de ônibus e mapa revisados

Um ônibus ou mapa pode trazer scripts próprios (pasta `scripts/`, veja o [SDK](PBSLoaderCommonUtils/SDK.md)). Na primeira
vez, o jogo pergunta ao jogador se eles podem rodar. Os pacotes revisados pela comunidade entram em `scriptsConfiaveis`
no catálogo, também por pull request, e rodam sem perguntar:

```json
"scriptsConfiaveis": [
  {
    "nome": "Painel do Torino 2014",
    "autor": "fulano",
    "onde": "Marcopolo Torino 2014 (ônibus)",
    "sha256": "<SHA-256 da DLL do pacote, 64 caracteres>"
  }
]
```

O instalador grava esses hashes em `%LOCALAPPDATA%\PBSLoaderCommonUtils\confiaveis.txt` sempre que aplica. Uma DLL nova (outro
hash) volta a perguntar até entrar no catálogo de novo. No pull request, mande o código-fonte do pacote junto (ou um link
para ele): a revisão é do código, não só do arquivo.

### Modo desenvolvedor

O MelonLoader carrega qualquer DLL que esteja em `Mods`, com ou sem release. Para o instalador não brigar com os seus
builds, marque **Modo desenvolvedor** e, em **pastas...**, aponte as pastas dos seus repositórios. O instalador procura
os projetos de biblioteca (`.csproj`) até 3 níveis abaixo e usa o build mais novo de cada um, de `bin\Release` ou
`bin\Debug`, no lugar do release:

- a coluna *Disponível* mostra `local`, e a *Situação* diz se o build é o mesmo que está em `Mods`;
- **Aplicar** copia o build quando ele é diferente do que está em `Mods`, e nunca troca um build pelo release;
- mods que ainda não estão no catálogo aparecem no fim da lista, com o nome da DLL, e podem ser instalados e removidos
  como os outros.

Sem janela, `--silencioso --dev` faz o mesmo com as pastas configuradas. Ao desligar o modo, o instalador volta a
comparar com os releases e oferece trocar os builds pela versão publicada.

### Usar a PBSLoaderCommonUtils no seu mod

Referencie a `PBSLoaderCommonUtils.dll` com `Private=false`, seja a da pasta `Mods` do jogo (já instalada pelo instalador), seja
o projeto deste repositório. A API está em [PBSLoaderCommonUtils/README.md](PBSLoaderCommonUtils/README.md).

## Versão nova do jogo

Quando o jogo atualiza, o hash do `GameAssembly.dll` muda e o instalador avisa que não conhece a versão. Depois de
testar os mods na versão nova, acrescente-a em `jogo.versoes` (o hash aparece no log do `--silencioso`) e nos
`versoesDoJogo` dos mods que funcionaram.

Para trocar a versão do MelonLoader, mude `melonloader` no catálogo: `versao`, a `url` do `MelonLoader.x64.zip` e o
`sha256` dele. Faça isso só depois de testar todos os mods do catálogo na versão nova.

## Compilar

Você precisa do [.NET SDK 8](https://dotnet.microsoft.com/download).

O instalador compila sem o jogo: `dotnet build Instalador -c Release`.

A PBSLoaderCommonUtils precisa do jogo com o MelonLoader instalado e aberto uma vez, porque as referências vêm de
`MelonLoader/Il2CppAssemblies`. Diga onde o jogo está com um `Local.props` (copie o `Local.props.exemplo`), com a
variável `PBS_DIR` ou com `-p:GameDir="..."`. O build copia a DLL para `Mods`; para só compilar, use `-p:Instalar=false`.

### Publicar um release

```powershell
.\release.ps1 instalador             # dist\PbsuLoader.exe, tag instalador-v<Version do Instalador.csproj>
.\release.ps1 pbsloadercommonutils   # dist\PBSLoaderCommonUtils.dll, tag pbsloadercommonutils-v<versão do MelonInfo>
.\release.ps1 pbsloadercommoninterface # dist\PBSLoaderCommonInterface.dll, tag pbsloadercommoninterface-v<versão do MelonInfo>
```

O script compila, calcula o SHA-256 e mostra os comandos `git tag` e `gh release create`. Cada componente tem o próprio
release. As bibliotecas levam junto o `<nome>.api.json`, de onde o site da documentação gera a referência da API. Suba a
versão antes de rodar (`Version` no `Instalador.csproj` ou o `MelonInfo` da biblioteca) e registre a mudança no
[CHANGELOG.md](CHANGELOG.md).

## Licença

Código sob [GPL-3.0](LICENSE). Sons sob CC BY 4.0 (veja [LICENSE-ASSETS.md](LICENSE-ASSETS.md)). O MelonLoader é da
LavaGang, sob Apache-2.0, e o instalador o baixa do release oficial; ele não é distribuído aqui.

Este projeto não é afiliado à MEP / Proton Bus Simulator e não contém arquivos do jogo.

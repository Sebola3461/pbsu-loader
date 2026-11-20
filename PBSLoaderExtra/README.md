# PBSLoaderExtra

Conteúdo Extra para o Proton Bus Simulator: ônibus feitos em GLB e descritos num `pacote.toml`, com texturas
comprimidas e, nas próximas etapas, materiais PBR próprios, rig, Lua, mapas, GPS e tráfego. Desenho completo em
`docs/DESENHO-FASE-EXTRA.md`. Precisa da PBSLoaderCommonUtils 2.2 e da PBSLoaderCommonInterface.

Esta é a versão 0.1 (etapa E1a): pacote, carga e ferramentas. O ônibus usa o chassi clássico do jogo e o VPP; os
materiais continuam os do Piglet, agora com texturas BC7/BC5.

## Criar um ônibus

```
extra new onibus "Proton Bus Mods/buses/Meu Onibus"
```

1. Exporte o modelo como `modelo.glb` na pasta. Os nós precisam ter os nomes que o jogo procura: `_wheel_fl_`,
   `_wheel_fr_`, `_wheel_rl_`, `_wheel_rr_` (mais eixos: `_wheel_rl2_`...), `_steering_wheel_` e as folhas de porta
   `_rdoor_1x1_`, `_rdoor_1x2_` (direita) ou `_ldoor_...` (esquerda). O chão é y = 0 e 1 unidade = 1 metro.
   Na exportação glTF do Blender, desligue **Data > Shape Keys > Use Sparse Accessor** (o Extra não lê accessor
   esparso) e não use compressão Draco/meshopt nem KTX2 (o Piglet do jogo não tem).
2. Ajuste o `pacote.toml` (o esquema em `docs/schemas/pacote.schema.json` dá autocompletar no VS Code com o Taplo).
3. `extra doctor <pasta>` confere sem gravar; `extra build <pasta>` gera tudo.

O `extra build` grava, sem mexer no que você escreveu:

| Arquivo | O quê |
|---|---|
| `../<pasta>.ini` | o ônibus que o jogo lista |
| `gerado/models.txt`, `wheels1.txt`, `engine1auto.txt`, `engine1manual.txt`, `rightdoorN.txt` | arquivos do jogo, tirados do modelo e do `pacote.toml` |
| `gerado/modelo.glb` | o GLB na convenção do jogo, com as imagens: é o que abre sem o PBSLoader |
| `gerado/sem_imagens.glb` e `gerado/texturas/*.dds` | o que o Extra usa: o mesmo GLB com imagens de 1×1 e as texturas em BC7 (cor, ORM) e BC5 (normal), com mipmaps |
| `gerado/build.json` | hashes de tudo; o Extra só usa o que bate |

### A frente do modelo

O glTF põe a frente em +Z, e o Piglet do jogo leva o +Z para o −Z da Unity: sem conversão, o ônibus chegaria de ré.
Com `frente = "+z"` (o padrão, que é o que o Blender exporta com a frente no −Y), o build gira o modelo 180° em torno
do eixo vertical. É uma rotação: a esquerda continua à esquerda. Use `frente = "-z"` só se o arquivo já estiver na
convenção do jogo. O doctor acusa ônibus de ré ou espelhado pela posição das rodas.

## No jogo

Com o PBSLoaderExtra instalado, o jogo abre o `sem_imagens.glb` (copiado para `UserData/PBSLoaderExtra/cache/`) e o
Extra põe as texturas comprimidas nos materiais depois que o ônibus aparece. Sem o PBSLoader, o jogo abre o
`modelo.glb` com as imagens: o ônibus funciona, sem compressão.

Erros do `pacote.toml` aparecem na tela (Avisos) e no log, com arquivo, linha e sugestão. Uma seção com erro fica
desligada; o ônibus sempre carrega.

### Modo desenvolvedor

Menu Mods → PBSLoader Extra → Modo desenvolvedor (ou `ModoDesenvolvedor = true` na seção `[PBSLoaderExtra]` do
`MelonPreferences.cfg`). Ele liga:

- recarga a quente do `pacote.toml` e das texturas: ao salvar, ou ao rodar `extra build` de novo. Um arquivo com erro
  mantém a última versão válida;
- avisos também para os avisos do pacote (sem o modo, só os erros);
- o lab: comandos por arquivo em `UserData/PBSLoaderExtra/lab/`, com o cliente `lab/extra_lab.py` (hora, clima,
  câmera, quadros, bench, foto, volante, porta, condução);
- o jogo continua rodando sem foco na janela.

## Para mods

O Tomlyn 0.20 (BSD-2) vai embutido no DLL do Extra e só é carregado quando nenhum outro está. Se outro mod carregar
uma versão diferente do Tomlyn antes, o .NET pode ligar o Extra à dele: erros de TOML estranhos nesse cenário são o
primeiro suspeito.

```csharp
var p = Extra.Pacotes.Onibus;            // null se o ônibus não é Extra
if (p != null) MelonLogger.Msg($"{p.Nome} {p.Versao}: {p.TexturasAplicadas} texturas, {p.Problemas.Count} problemas");
Extra.Pacotes.PacoteAplicado += () => { /* texturas no lugar ou pacote recarregado */ };
```

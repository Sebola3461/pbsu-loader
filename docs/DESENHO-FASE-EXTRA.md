# Fase Extra: desenho (etapa 1)

Branch `fase-extra` do repositório `L:\pbs_dump\pbsu-loader`. Este documento é só desenho e não tem código. Data: 2026-11-19.
Autor: Maestro (Claude Code), com as decisões do usuário de 2026-11-18 e 2026-11-19.

Marcas: **[Certo]** evidência no código, nos dumps ou em medida; **[Provável]** inferência forte; **[Suposição]**
lacuna preenchida, a confirmar. Os itens que dependem da E0 (reconhecimento, em andamento com o Escafandro) estão
marcados com **(E0)**.

## 0. O que precisa ser dito antes

1. **O jogo já carrega GLB de ônibus e de tile** (E0, seção 18). [Certo] O ônibus usa `part{N}_gltf` no arquivo
   `models`, e o mapa usa `.glb` na pasta `tiles/`, os dois pelo Piglet. O Extra segue o **caminho A**: o `extra
   build` gera o `.ini` e os arquivos auxiliares apontando para o GLB, e o jogo monta o veículo. Trocar nós depois
   do spawn (caminho B) foi descartado. O jogo liga rodas, portas, luzes e volante pelo **nome do nó** dentro de uma
   função inlined, então trocar um nó deixa referências penduradas. Depois do spawn, o Extra só troca **conteúdo**
   (materiais, texturas) e acrescenta componentes próprios (rig, sondas).
2. **"Fase" já tem outro sentido no SDK.** [Certo] `Sdk.Fase` é Menu, Seleção, Carregando ou Dirigindo. "Fase
   Extra" é o nome para o público. No código, o assembly é `PBSLoaderExtra` e o namespace é `Extra`.
3. **Cenário de projeto: só a Common (Utils + Interface) e o Extra instalados** (D11). Nenhum mod nosso entra como
   dependência, nem como fonte compartilhada. Os shaders de material são escritos do zero no Extra. O risco: sem o
   BG3, o jogo não tem reflexo útil. [Certo] A sonda global do Enviro nunca é renderizada e sai preta, e as cenas
   têm só 2 sondas (DESENHO-3.0, 3.5 e 12). Sem uma sonda própria, metal, verniz e vidro PBR ficam escuros. Por isso
   o Extra traz os reflexos do próprio conteúdo (seção 7.4).
4. **O jogo é limitado pelo processador.** [Certo] Cerca de 42 fps sem mod na máquina de teste (DESENHO-3.0, 0.3).
   Cada módulo do Extra tem orçamento em ms na thread principal e em chamadas de desenho (seção 14).
5. **O VPP fica para o fim** (decisão do usuário). Até a E6, o ônibus Extra roda no VPP do jogo, configurado pelo
   `.ini` como hoje.

## 1. O que o jogo já tem

| Fato | Confiança | Uso no Extra |
|---|---|---|
| Piglet (glTF 2.0) no build; o jogo usa em `CarregaGLB` para ônibus (`part{N}_gltf`) e tiles (`tiles/*.glb`). Sem Draco nem KTX2. Importação passo a passo por quadro | [Certo] E0; só `Piglet/MetallicRoughnessOpaque` provado no build | Caminho A |
| O jogo lê `.glb`/`.gltf` (filtros `*.glb`, caminho de uma carga `.glb` nas strings) | [Provável] | Já existe um caminho de carga GLB para seguir |
| GPS: `LineRendererGPS` liga transforms filhos (`_gps_`, `ROOT GPS`) desenhados pelo autor | [Certo] | O importador lê essa polilinha como sugestão de rota |
| Tráfego: INI em `aivehicles/`, `aibuses_v1/`, `aipeople/`, `aitrains/`, `trafficlights/` + nós `from_3d` do tile. `disableNativeTraffic` só afeta os carros | [Certo] E0 | Importador lê os caminhos `from_3d`; o `_gps_` é só desenho |
| `Linha.ProximaParada` é estimativa, porque o jogo não guarda o itinerário em ordem | [Certo] SDK.md | Com o grafo e as linhas, vira exata |
| Scripts de conteúdo (DLL) com pergunta de confiança, `Pacote`, `Salvos`, `Pacote.Harmony` | [Certo] SDK.md | Degrau 4 da escada; o Extra reaproveita `Pacote` |
| AmplifyImpostors no build | [Certo] DummyDll | Impostor de prefab à distância |
| Câmera da partida em deferred + HDR em execução, mesmo com o serializado em forward/LDR | [Certo] medido na E0 do BG3 | Materiais do Extra com passe deferred; emissivo em HDR |
| Lab do BetterPhysics (`ManeuverRunner`, `SetupReport`, `WheelLoads`) | [Certo] | Medição da E6 |

## 2. Decisões tomadas

| # | Decisão | Quem | Data |
|---|---|---|---|
| D1 | Modelo em **GLB** (Piglet). FBX recusado como formato de runtime | usuário | 2026-11-19 |
| D2 | Configuração em **TOML**, chaves em **português sem acento** | usuário | 2026-11-19 |
| D3 | Shaders de **material** no PBSLoaderExtra, escritos do zero; o Extra não mexe na iluminação global nem no pós do jogo | usuário | 2026-11-19 |
| D4 | **Lua em sandbox** (MoonSharp) na E2 | usuário | 2026-11-19 |
| D5 | Nome no código: `PBSLoaderExtra` | usuário | 2026-11-19 |
| D6 | **Plugin de Blender** (4.2 LTS ou mais novo), dono: recruta novo (Sonnet) | usuário | 2026-11-19 |
| D7 | Ônibus antes de mapa | usuário | 2026-11-19 |
| D8 | Importar `ai_traffic` e `_gps_` dos mapas clássicos para o grafo | usuário | 2026-11-19 |
| D9 | VPP por último (E6), decidido por medição | usuário | 2026-11-19 |
| D10 | O Extra só roda com o PBSLoader | usuário | 2026-11-18 |
| D11 | Cenário de projeto: só Utils, Interface e Extra instalados. Nenhuma dependência, nem fonte compartilhada, com os outros mods (BG3, AndarAPe, CarregamentoRapido, MotorReal...) | usuário | 2026-11-19 |
| D12 | **Caminho A**: o `.ini` gerado aponta para o GLB e o jogo monta o ônibus; depois do spawn só se troca conteúdo, nunca nó | Maestro (delegado) | 2026-11-19 |
| D13 | Conteúdo Extra **degrada** sem o PBSLoader (GLB simples, sem rig nem materiais do Extra). Ajusta a D10: o Extra completo só roda com o loader | Maestro (delegado) | 2026-11-19 |
| D14 | API C# pública do Extra em **português**, coerente com o SDK; código interno em inglês | Maestro (delegado) | 2026-11-19 |
| D15 | Dono do `PBSLoaderExtra`: **Ferrolho**; recruta próprio se o volume crescer na E3 | Maestro (delegado) | 2026-11-19 |
| D16 | Voz do GPS: **frases gravadas** por idioma, TTS do Windows de reserva | Maestro (delegado) | 2026-11-19 |
| D17 | Pedestres do mapa Extra ficam **com o jogo** até depois da E5 | Maestro (delegado) | 2026-11-19 |

## 3. Arquitetura

### 3.1 Três peças compartilhadas

1. **Pacote** (`pacote.toml`): ônibus, mapa, biblioteca de prefabs ou biblioteca de veículos de IA. Tem id, versão,
   dependências e `sdkMinimo`.
2. **Barramento de sinais**: todo valor lido do jogo vira um sinal com nome. Rig, sons, telas, Lua e GPS leem dele
   (seção 5).
3. **Grafo viário**: faixas, conexões, semáforos, paradas e linhas. GPS, tráfego, letreiro e editor usam o mesmo
   grafo (seção 9).

### 3.2 Escada de poder

O criador só sobe o degrau de que precisa.

| Degrau | Uso | Ferramenta |
|---|---|---|
| 1. TOML declarativo | Ponteiro, luz, LED, botão, porta, compartimento, material | Blender (plugin) ou editor de texto |
| 2. Expressão inline | Condição e fórmula numa linha (`quando = "eletrica e ar.pressao < 6"`) | Idem |
| 3. Lua em sandbox | Computador de bordo, menus de tela, lógica com estado | Editor de texto; sem compilar e sem pergunta de confiança |
| 4. DLL C# (já existe) | Tudo | Visual Studio; pergunta de confiança |

### 3.3 Módulos e donos

```
PBSLoaderCommonUtils  (Ferrolho)  SDK. Ganha: registro de sinais (Sinais), fachada neutra de física (só na E6)
PBSLoaderExtra        (Ferrolho, ver P2)
  Packages     pacote.toml, dependências, cache, hot reload, carregador tolerante
  Models       GLB via Piglet, cache de malha e textura
  Materials    materiais.toml -> shaders próprios do Extra, sondas de reflexo do conteúdo Extra
  Rig          rig.toml: animações, telas, interações; expressões; Lua
  Prefabs      bibliotecas, instâncias, LOD, impostor
  Roads        grafo viário, rotas, linhas, importador clássico
  Gps          rota, voz, desvio, horário
  Traffic      IA nova sobre o grafo
PBSLoaderCommonInterface (Vitral)  inspetor de dev, telas do GPS, conteúdo Extra na seleção, erros do carregador
BetterMapEditor                   ajuste no jogo de instâncias e grafo (mesma regra de conflito do ADR-001)
blender/pbsloader_extra  (recruta novo)  plugin de Blender
ExtraCli                 (Crivo)   `extra new`, `extra build`, `extra doctor`
```

Pastas no repositório: `PBSLoaderExtra/`, `ExtraCli/`, `blender/pbsloader_extra/` e `docs/`, ao lado da Utils e da
Interface. O instalador traz o `PBSLoaderExtra` como dependência de qualquer pacote Extra do catálogo.

[Provável] O Extra fica num assembly próprio por dois motivos: é grande, e só faz falta para quem tem conteúdo Extra.
Assim ele é versionado sem mexer no `Sdk.Versao`.

## 4. Formato dos pacotes

### 4.1 Arquivos

| Arquivo | Quem escreve | Conteúdo |
|---|---|---|
| `pacote.toml` | pessoa ou plugin | manifesto |
| `*.glb` | Blender (plugin) ou qualquer exportador glTF | modelo, hierarquia, animações, PBR base |
| `materiais.toml` | pessoa ou plugin | material por nome; sobrescreve o PBR do GLB |
| `rig.toml` | pessoa ou plugin | animações, telas, interações (ônibus e prefab) |
| `sons.toml` | pessoa | camadas de som ligadas a sinais |
| `lua/*.lua` | pessoa | degrau 3 |
| `instancias.toml` | plugin ou editor | prefabs posicionados por tile (mapa) |
| `viario.toml` | plugin, editor ou importador | grafo viário (mapa) |
| `linhas.toml` | pessoa ou plugin | linhas, paradas em ordem, horários (mapa) |
| `scripts/` | como hoje | degrau 4 |

`instancias.toml` e `viario.toml` são gerados. Ficam em TOML para dar para ler e comparar versões, e o jogo usa o
cache binário.

### 4.2 `pacote.toml`

```toml
id         = "fulano.torino2014"
nome       = "Marcopolo Torino 2014"
autor      = "fulano"
versao     = "1.0.0"
tipo       = "onibus"            # onibus | mapa | prefabs | veiculos
sdkMinimo  = "2.0"
extraMinimo = "1.0"

[modelo]
arquivo = "torino.glb"
interior = "torino_interior.glb"  # opcional; carregado só com a câmera dentro ou perto

[dependencias]
"fulano.paineis-comuns" = "1.2"
```

### 4.3 Regras do esquema TOML

- Sem `[[tabelas em array]]`. Tudo é seção com nome (`[ponteiros.velocimetro]`).
- Chaves sem acento. Valores de texto aceitam acento.
- Unidade no nome, como no SDK (`cursoMm`, `atrasoS`).
- Todo campo tem padrão. O mínimo de um ponteiro é `no` e `sinal`.
- Um JSON Schema por arquivo, publicado no repositório. Ele alimenta o Taplo (autocompletar no VS Code), o
  `extra doctor` e o plugin de Blender. Os três usam a mesma fonte da verdade.

### 4.4 Carregador tolerante

1. Erro em português, com arquivo, linha e sugestão: `rig.toml, linha 12: "esquerda" precisa de aspas`.
2. Chave desconhecida vira aviso com a sugestão mais próxima (distância de edição): `"gira" não existe. Você quis
   dizer "girar"?`.
3. Isolamento por seção: uma seção com erro fica desligada, e o resto do arquivo carrega.
4. Hot reload (modo dev) mantém a última versão válida e mostra o erro pelos Avisos da Interface.
5. Erro de pacote nunca derruba o ônibus nem o mapa. No pior caso, o modelo aparece sem rig.

## 5. Sinais e expressões

### 5.1 Nomes

Os sinais seguem as fachadas do SDK, em camelCase e sem acento:

| Prefixo | Exemplos | Fonte |
|---|---|---|
| `veiculo.` | `velocidadeKmh`, `odometroTotalKm`, `eletrica`, `parado` | `Veiculo` |
| `motor.` | `ligado`, `rpm`, `carga`, `torqueNm` | `Veiculo.Motor` |
| `cambio.` | `marcha`, `marchaTexto`, `retarderNivel` | `Veiculo.Cambio` |
| `pedais.` | `acelerador`, `freio`, `freioDeMaoPuxado`, `direcao` | `Veiculo.Pedais` |
| `luzes.` | `farol`, `seta`, `pisca`, `re`, `freio`, `internas` | `Veiculo.Luzes` |
| `portas.` | `algumaAberta`, `porta1`, `porta2` | `Veiculo.Portas` |
| `cabine.` | `paradaSolicitada`, `limpadores`, `arCondicionado` | `Veiculo.Cabine` |
| `ar.` | `pressao`, `alarme`, `freioMolas` | `Simulacao.Ar` |
| `tempo.`, `clima.` | `hora`, `noite`, `molhado` | `Mundo` |
| `linha.`, `gps.` | `nome`, `proximaParada`, `distanciaM`, `atrasoMin` | `Linhas`, GPS do Extra |
| `estado.` | estados próprios do pacote (`estado.tampa`) | rig e Lua |
| `dados.<Mod>.` | valores publicados por outros mods | `Dados.Publicar` |

O registro mora na Utils (`Sinais`). Os sinais são lidos uma vez por quadro, só os que algum pacote usa. Enum vira
texto (`luzes.seta == "esquerda"`). O `extra doctor` e o inspetor listam todos os sinais com o valor atual.

### 5.2 Expressões

- Literais: números, `"texto"`, `verdadeiro`, `falso`.
- Operadores: `e`, `ou`, `nao`, `==`, `!=`, `<`, `<=`, `>`, `>=`, `+`, `-`, `*`, `/`.
- Funções: `se(c, a, b)`, `lim(x, min, max)`, `min`, `max`, `abs`, `fmt(x, "000.0")`, `pisca(hz)`,
  `atraso(expr, s)`, `subiu(expr)`, `desceu(expr)`.
- As expressões são compiladas na carga para delegates, sem alocação por quadro. Não há laço nem chamada de método do
  jogo: o que precisar disso sobe para o Lua.

## 6. Rig: animação e interação (ônibus e prefabs)

### 6.1 Exemplo

```toml
[ponteiros.velocimetro]
no    = "ponteiro_vel"
sinal = "veiculo.velocidadeKmh"
girar = "z"
mapa  = [[0, -135], [60, 0], [120, 135]]   # km/h -> graus
mola  = 0.15                                # agulha com inércia

[luzes.freio_mao]
no     = "led_fm"
quando = "pedais.freioDeMaoPuxado e veiculo.eletrica"

[telas.odometro]
material = "lcd_painel"
fonte    = "7seg"
texto    = "fmt(veiculo.odometroTotalKm, \"000000.0\")"

[partes.tampa_motor]
clipe   = "abre_tampa"          # animação do Blender
estados = ["fechada", "aberta"]
clicar  = "col_tampa"

[botoes.farol]
no     = "btn_farol"
acao   = "comando.farolBaixo"
tipo   = "basculante"
cursoMm = 8
```

### 6.2 Primitivas

| Seção | O que faz |
|---|---|
| `ponteiros` | gira, move ou escala um nó por um sinal, com curva por pontos |
| `luzes` | liga emissivo, objeto e luz real por uma condição |
| `visiveis` | mostra ou esconde nós |
| `materiais` | anima propriedade de material (cor, intensidade, deslocamento de UV) |
| `formas` | peso de blendshape por sinal |
| `clipes` | **clipe do Blender comandado por sinal**: o sinal escolhe o tempo do clipe (0 a 1) |
| `partes` | máquina de estados com clipe (porta, tampa, compartimento, janela) |
| `telas` | texto, barras e ícones numa textura (7 segmentos, dot-matrix, LCD, TFT) |
| `botoes` | interação: botão, basculante, giratório, alavanca, arrasto |
| `sons` | som 3D por evento ou camada por sinal (também em `sons.toml`) |

Modificadores comuns: `mapa` (curva), `mola` (overshoot), `suavizar`, `atrasoS`, `pisca`, `limites`.

### 6.3 Interação

- Collider de clique ou arraste, com destaque ao passar o mouse e cursor pela `Mouse` do SDK.
- `acao` pode ser um `Comandos.*` do SDK (`comando.farolBaixo`), um estado (`estado.tampa = alternar`), um evento
  para o Lua (`lua.onBotao`) ou o próximo estado de uma `parte`.
- Funciona sem nenhum outro mod: clique com o cursor solto (tecla de interação do Extra, registrada em `Atalhos`).
  Um mod a pé, se estiver instalado, pode acionar o mesmo `botao` por uma API pública do Extra, sem o Extra
  depender dele.

### 6.4 Lua (degrau 3)

- MoonSharp com o preset de sandbox mais fechado: sem `io`, `os`, `load`, `require` de arquivo nem acesso a .NET.
- API: `sinal("motor.rpm")`, `estado.x = ...`, `comando("farolBaixo")`, `aviso(...)`, desenho em `telas`
  (`tela:texto`, `tela:barra`, `tela:icone`).
- Orçamento de instruções por quadro. Quem estoura é pausado, e o jogador vê um aviso.
- Sem pergunta de confiança, porque não acessa disco, rede nem o jogo fora da API. O hash fica registrado igual aos
  scripts DLL.
- [Suposição] (E0) MoonSharp roda no runtime do MelonLoader 0.7.3 sem ajuste.

### 6.5 Desempenho

- Bindings compilados na carga. O interior só é avaliado com a câmera dentro ou a menos de 15 m.
- Telas desenhadas em textura só quando o valor mostrado muda, com limite de taxa por tela.

## 7. Materiais (PBR)

O shader é a parte pequena. O PBR correto depende de sete pilares, e dois deles estão quebrados no jogo puro: o
reflexo de ambiente (7.6) e a resposta da câmera (7.7).

### 7.1 Arquivo

O PBR metallic-roughness do GLB é a base. O `materiais.toml` muda tipo e parâmetros por nome de material, sem
reexportar o modelo.

```toml
[pintura_externa]
tipo     = "pintura"
verniz   = 0.9
flocos   = 0.2
camadas  = ["logos.png", "sujeira.png"]   # decal por máscara sobre a base

[vidro_lateral]
tipo        = "vidro"
transmissao = 0.6
sujeira     = 0.1

[led_painel]
tipo   = "emissivo"
nits   = 400            # convertido pela constante da 7.7

[painel_plastico]
normalDirectX = true    # mapa assado com o verde para baixo (Substance)
```

Tipos: `padrao`, `pintura` (verniz, flocos, camadas), `vidro` (tingido, sujo, chuva), `plastico` (detail normal),
`emissivo`, `decal`, `tecido`, `borracha`.

### 7.2 Espaço de cor e texturas

- [Certo] O projeto está em Linear (PlayerSettings).
- Cor base e emissivo são sRGB. Normal, ORM e máscaras são lineares. O Extra decide o flag pelo papel da textura no
  glTF, nunca pela extensão.
- O Extra carrega as texturas no lugar do Piglet. O `extra build` comprime em BC7 (cor, ORM) e BC5 (normal), com
  mipmaps, e grava no cache. [Provável] `Texture2D.Compress` em runtime só faz DXT, e o Piglet não lê KTX2 sem o
  KtxUnity. Sem o `extra build` (pacote cru em modo dev), a carga usa PNG/JPG sem compressão e avisa.
- Filtro anisotrópico sempre.

### 7.3 Modelo de material

- [Certo] ORM do glTF: oclusão no R, rugosidade no G, metal no B. Os shaders do Extra leem o ORM direto, sem
  reempacotar para o layout do Standard (metal no R, smoothness no A).
- Smoothness = 1 − rugosidade perceptual (mesma convenção do glTF).
- A oclusão do material só afeta a luz indireta, como no Standard.

### 7.4 Normais e tangentes

- [Certo] glTF e Unity usam o verde para cima. `normalDirectX = true` inverte o verde. O `extra doctor` tenta
  detectar mapas invertidos.
- Tangentes em MikkTSpace, exportadas pelo Blender (o plugin força). [Provável] O recálculo da Unity não é
  MikkTSpace exato e cria costura no normal assado. Sem tangentes no GLB, o Extra calcula MikkTSpace na carga e
  guarda no cache.

### 7.5 Luz direta: a da Unity

- [Certo] O jogo roda em deferred + HDR em execução. Os shaders do Extra escrevem o G-buffer no layout padrão
  (albedo + oclusão, especular + smoothness, normal, emissivo/HDR). A luz vem do deferred da própria Unity (GGX,
  Smith, Schlick).
- Assim, sol, sombras e as luzes do mapa iluminam o conteúdo Extra igual ao resto do mundo.
- Projeto Unity próprio (`PBSLoaderExtra/Shaders`, editor 2020.3.39f1), bundle próprio. Nada do BG3 (D11).

### 7.6 Reflexo de ambiente (IBL)

- [Certo] A sonda global do Enviro sai preta e as cenas têm só 2 sondas. Sem IBL próprio, metal, verniz e vidro
  ficam escuros.
- **Especular:** sonda do ônibus em tempo real, fatiada (`ReflectionProbeTimeSlicingMode.IndividualFaces`), mips
  filtrados para GGX, projeção em caixa. No mapa Extra, sondas por tile assadas no carregamento e guardadas no
  cache. Prefab pode declarar sonda local (túnel, garagem, terminal).
- **Difuso:** [Certo] E0b: o ambiente do jogo puro é **Flat** (uma cor só, intensidade 0,751; céu ao meio-dia
  0,45/0,52/0,57). Sem direção nenhuma, o difuso fica chapado, e o SH próprio deixa de ser refinamento e passa a ser
  necessário. O Extra calcula os harmônicos esféricos da própria sonda **na GPU**: `Extra/SHProject` projeta o cubemap numa textura
  7x1 RGBAFloat (layout `unity_SHAr..SHC`), que os shaders do Extra leem por `MaterialPropertyBlock` (`_ExtraSH`,
  `_ExtraUseSHTex`). [Certo] O jogo não tem AsyncGPUReadback, e a leitura síncrona custava 7 a 11 ms por sonda.
  Nada em `RenderSettings` (D3). Detalhes na nota contrato-materiais (2026-11-20 b).
- **Interior:** sonda separada com caixa do tamanho do salão, para o painel e os bancos não refletirem o céu.
  Oclusão especular pela AO do material.
- Ônibus Extra em mapa clássico: sondas do ônibus (externa e interior).

### 7.7 Resposta da câmera e unidades

- Exposição e curva de tom são globais e ficam com o jogo (D3). O conteúdo Extra é **calibrado para a resposta do
  jogo puro**.
- Correção: o built-in não tem unidade física de luz. `nits` no `materiais.toml` vira valor de emissivo por uma
  constante "unidade do jogo por nit", medida com a luminância de referência do jogo (céu e sol ao meio-dia, sob a
  exposição e a curva de tom dos perfis PPv2).
- [Certo] E0b: o PPv2 do jogo **não roda** no Ultra padrão (as opções desligam os efeitos; `PostProcessLayer` 0 no
  diagnóstico). Quem dá a resposta da câmera é o **Beautify** (Kronnect) na `MEPCAMERA`: **tonemap ACES**,
  contraste e brilho 1,0, bloom 0,2 com limiar 0,75, sem adaptação de olho (exposição fixa). [Provável] Ele é ligado
  por `AplicaEfeitosCamera` quando `usarEfeitos` vale 2 (Ultra). A E0c confirma `enabled`, tonemap e HDR em execução.
- Referências do Enviro 2.0.4 (um perfil): sol ao meio-dia 1,504, lua à noite 0,841, reflexo global 0,75, skybox
  procedural com exposição 1,5.
- Com ACES e exposição fixa, a constante "unidade do jogo por nit" sai da luminância do céu e do sol sob esse
  ACES. A carta de referência (7.9) mede isso na E1.
- **Constante medida (E1b, 2026-11-20): k = 7,03 × 10⁻⁵ unidade do jogo por nit** (1 unidade ≈ 14.200 nits).
  Método (lab `carta` + `medir`): esfera da carta com albedo 240 sRGB (ρ = 0,871 linear), Extra/Standard, rugosidade
  0,5; câmera HDR própria, sem pós (o Beautify só existe na MEPCAMERA), do lado do sol, média 4×4 do centro. Meio-dia,
  "Clear Sky", sol do Enviro com intensidade 1,504 a 87,6° de elevação, GraficosLab. Leitura: L_jogo = 1,950
  (Y de Rec. 709). Referência real: difusor branco sob E = 100 klux (sol + céu limpo ao meio-dia), L = ρE/π =
  27.736 nits. k = 1,950 / 27.736. [Certo] a medida no jogo; [Suposição] os 100 klux, valor típico de literatura
  (de 90 a 120 klux): k escala com o inverso de E. O runtime usa `_EmissionColor = nits · k`
  (`ExtraMaterials.GameUnitsPerNit`), e o plugin converte força de emissão do Blender em nits dividindo por k (o HDRI
  exportado do jogo sai em unidade do jogo, então 1 unidade de cena do Blender = 1 unidade do jogo).
- **Risco restante:** em qualidades abaixo do Ultra, o Beautify pode ficar desligado, e aí não há curva de tom. O
  conteúdo é calibrado para o Ultra, e o Extra mostra um aviso só no modo dev quando a câmera estiver sem tonemap.
  Sem exceção à D3.

### 7.8 Tipos além da base

| Tipo | Implementação |
|---|---|
| Verniz | [Certo] não cabe no G-buffer, e o ForwardBase de um shader deferred não roda. Material a mais `Extra/PaintCoat` (forward, Blend One SrcAlpha, F0 0,04, base atenuada pelo Fresnel), só nas peças com `verniz > 0`. Peça com vários submeshes recebe renderer filho `extra_coat_<peça>`, com visibilidade igual à do pai. Não recebe luz pontual (ForwardAdd só se a medida noturna pedir). Detalhes na nota contrato-materiais (2026-11-20) |
| Flocos | ruído no normal do lobo de base, escala pela distância |
| Vidro | transparente forward: Fresnel de superfície fina, transmissão tingida, reflexo da sonda, sujeira e chuva por máscara |
| Serrilhado especular | rugosidade aumentada pela variação do normal nos mips (Toksvig) |

### 7.9 Validação

- **Modo de validação no jogo** (inspetor): vistas de albedo, rugosidade, metal e normal; destaque de valor fora da
  faixa (albedo dielétrico fora de ~30–240 sRGB, metal com albedo escuro, rugosidade 0).
- **`extra doctor`:** as mesmas regras sobre as texturas, antes de abrir o jogo.
- **Carta de referência:** prefab com esferas (escala de albedo, grade metal × rugosidade, ColorChecker). A sonda do
  jogo exportada como HDRI renderiza a mesma carta no Blender. Comparar os dois é o critério de pronto do material
  na E1 e a fonte da constante da 7.7.

### 7.10 Limites e convivência

- O Extra não troca material de conteúdo clássico nem a luz global.
- Os renderers do Extra levam a marca `extra/` (prefixo de material), para um mod de gráficos poder ignorá-los.

## 8. Prefabs (mapas)

- Um prefab é uma pasta com `prefab.toml`, GLB, `materiais.toml` e, se quiser, `rig.toml`.
- `prefab.toml`: LODs (`lod0` a `lod3`, distância), impostor (sim/não), colliders, luzes com regra de dia e noite, e
  um **comportamento** pronto: `semaforo`, `parada`, `poste`, `placa`, `zonaDeSom`, `janelasNoturnas`.
- Bibliotecas (`tipo = "prefabs"`) são compartilhadas por id: `fulano.postes/poste_led`. Viram dependência do mapa
  no catálogo.
- `instancias.toml` por tile: prefab, posição, rotação, escala e overrides (cor, texto da placa, fase do semáforo).
- Desenho com GPU instancing por prefab e material. Impostor do AmplifyImpostors à distância. [Suposição] (E0) O
  AmplifyImpostors funciona em runtime para prefab carregado de GLB.
- Tiles do mapa Extra são GLB em `<mapa>/tiles/`, que o `GerenciaModMapa1.CarregaTile` já abre [Certo]. As instâncias
  de prefab entram depois do `CarregaTile` e antes do `MepGridManager.AtribuiTodosOsObjetosAgora` (público, não
  inlined), para usar a grade de ativação por distância do jogo [Provável].
- Nomes de nó do GLB não podem conter os trechos que o jogo interpreta (`_det1.`, `_rand_N_`, `_gps_`, `_red_N_path`...).
  O `extra doctor` avisa.

## 9. Grafo viário, linhas e GPS

### 9.1 Modelo

| Entidade | Campos |
|---|---|
| Nó | id, posição, tipo (junção, fim, retorno) |
| Faixa | id, polilinha, sentido, largura, velocidade, permissões (`carro`, `onibus`, `pedestre`, `corredor`), faixa vizinha à esquerda e à direita |
| Conexão | faixa de origem → faixa de destino, tipo (`livre`, `preferencial`, `pare`, `semaforo`), fase do semáforo |
| Semáforo | id, fases (quais conexões ficam verdes), tempos, prefab ligado |
| Parada | id, faixa, posição na faixa, lado, prefab ligado (o `MEPBusStop` continua sendo do jogo) |
| Linha | nome, letreiro, paradas em ordem, ida e volta, horários (opcional), restrições extras |

### 9.2 Autoria

- Blender: faixas como curvas com propriedades do plugin; o plugin gera as conexões nas junções por proximidade e
  ângulo e deixa o autor corrigir.
- BetterMapEditor: ajuste no jogo, com a regra de conflito do ADR-001 (SHA-256 mudou → para e pergunta).
- Importador clássico (D8): `ai_traffic` vira faixas e conexões; `_gps_` vira sugestão de rota de cada linha.
  (E0) formato desses arquivos.

### 9.3 GPS

- Rota por A* no grafo, com custo em tempo e respeito às permissões do ônibus (corredor, proibições).
- Saída: faixa da rota desenhada na pista, minimapa e próxima instrução (Interface, Vitral), voz por pacote de áudio
  por idioma, com TTS do Windows de reserva.
- Desvio: fora da rota por mais de 30 m durante 5 s → recalcula e avisa "volte ao itinerário".
- Linha: próxima parada exata, distância, horário previsto, adiantado ou atrasado.
- Eventos do mapa (obra, desvio) fecham faixas no grafo; GPS e tráfego respeitam.
- O SDK ganha `Linha.ProximaParada` exata quando há grafo, e mantém a estimativa quando não há.

## 10. Tráfego de IA

- **Modelo:** IDM (seguimento) + MOBIL (troca de faixa), aceitação de brecha nas conexões `preferencial` e `pare`,
  obediência às fases do semáforo do grafo.
- **Comportamento com o jogador:** cede ao ônibus saindo do ponto, respeita o corredor, buzina quando bloqueado,
  colisão por collider cinemático.
- **Perfis:** carro, moto, caminhão, ônibus de IA rodando linhas de `linhas.toml` e parando nos pontos.
- **Densidade:** por hora do dia e por zona do mapa; limites das `Opcoes` do jogo continuam valendo.
- **Execução:** núcleo de simulação em arrays, numa thread de trabalho, sem tocar na Unity (respeita a regra do SDK).
  A thread principal só aplica as transforms dos veículos visíveis. Níveis: perto (completo), médio (sem troca de
  faixa) e longe (agregado, sem objeto).
- **Veículos:** bibliotecas `tipo = "veiculos"` com GLB, `materiais.toml` e `perfil.toml` (dimensões, aceleração,
  comportamento). Pool por modelo.
- **Convivência** [Certo] E0: `disableNativeTraffic` só decide os carros nativos e só vale se `aicars_v1/` tiver algum
  `.txt`. Ônibus de IA, pedestres, trens e semáforos não dependem dela. O mapa Extra zera os carros e ônibus do jogo
  por `maxCars`/`maxBuses` do `MEPAI_Traffic_System_Controller`. Pedestres ficam com o jogo (P4). Semáforos do mapa
  Extra são do grafo e não usam `trafficlights/`. O ônibus do jogador consulta semáforo e carro à frente em
  `MEPControlesBus.VeSeTemCarroOuSemaforoAFrente`, que a E5 precisa atender também para a IA nova.
- [Provável] E0: thread de trabalho é segura (.NET 6; outros mods do repositório já usam), desde que não toque em objeto Unity ou Il2Cpp.

## 11. Ferramentas do criador

### 11.1 Plugin de Blender (`blender/pbsloader_extra`)

- Blender 4.2 LTS ou mais novo. O formato continua editável à mão; o plugin só gera os arquivos.
- **Exportar pacote:** GLB com preset travado (eixos, escala, tangentes) + `pacote.toml`, `materiais.toml` e `rig.toml`.
- **Materiais:** lê o Principled BSDF e grava o tipo e os parâmetros; presets de pintura, vidro, LED e plástico.
- **Rig:** painel para marcar um objeto como ponteiro, LED, botão, parte ou tela, escolher o sinal e ajustar a curva.
  Prévia com slider de sinal falso.
- **Mapa:** biblioteca de prefabs como Asset Library, instâncias por link, faixas como curvas, paradas e linhas.
- **Validar:** chama as mesmas regras do `extra doctor`.
- **Enviar ao jogo:** exporta na pasta do mod; o hot reload faz o resto.

### 11.2 `ExtraCli`

- `extra new onibus|mapa|prefabs|veiculos`: esqueleto do pacote.
- `extra build`: gera o `.ini`, `models`, `wheels1`, `engine1auto` e os arquivos de porta (caminho A), um GLB sem imagens e as texturas BC7/BC5, e calcula os hashes.
- `extra doctor`: polígonos, chamadas de desenho estimadas, texturas grandes, LOD faltando, material sem tipo, nó do
  rig inexistente, sinal desconhecido. Saída em texto, com nível (erro, aviso, dica).
- `extra schema`: escreve o JSON Schema do `pacote.toml` a partir da mesma definição que o carregador usa
  (`PBSLoaderExtra/Format/Schema.cs`); publicado em `docs/schemas/pacote.schema.json`.
- Bibliotecas (E1a), todas com licença permissiva, versão fixa e publicada há mais de duas semanas:

  | Biblioteca | Versão | Licença | Onde | Por quê |
  |---|---|---|---|---|
  | Tomlyn | 0.20.0 | BSD-2-Clause | Extra (embutida no DLL) e `ExtraCli` | parser TOML com árvore de sintaxe e diagnósticos com linha. A 0.20 é a última sem dependências; da 1.0 em diante ela puxa System.Text.Json 10, que não cabe no runtime .NET 6 do MelonLoader |
  | BCnEncoder.Net | 2.3.0 | MIT ou Unlicense (puxa CommunityToolkit.HighPerformance 8.4, MIT) | só `ExtraCli` | compressão BC7/BC5 em C# puro, sem Blender, sem binário nativo |
  | StbImageSharp | 2.30.16 | domínio público ou MIT | só `ExtraCli` | leitura de PNG/JPG |

  O jogo não decodifica nada: o Extra lê o DDS (cabeçalho DX10) e sobe os blocos BC direto para a GPU.

### 11.3 No jogo (modo dev)

- Hot reload de TOML, Lua, GLB e texturas.
- Inspetor (Interface): clicar numa peça mostra o nome do nó, o material e os bindings; lista de sinais ao vivo;
  slider para forçar um sinal.

## 12. Segurança

- Arquivos do pacote não saem da pasta dele (mesma regra de `Pacote.Caminho`).
- Lua sem acesso a disco, rede, .NET ou jogo fora da API; orçamento de instruções.
- Cache em `UserData/PBSLoaderExtra/cache/<sha256>`, nunca na pasta do pacote; invalidado pelo hash do arquivo de
  origem e pela versão do Extra.
- DLL de conteúdo continua com a pergunta de confiança e o catálogo de confiáveis.
- O instalador mantém as regras de zip e SHA-256 que já tem.

## 13. Compatibilidade

| | Mapa clássico | Mapa Extra |
|---|---|---|
| Ônibus clássico | como hoje | funciona; GPS e IA novos |
| Ônibus Extra | funciona; GPS só com o grafo importado | completo |
| Sem o PBSLoader | o ônibus carrega pelo jogo, com o GLB e os materiais do Piglet, sem rig e sem os materiais do Extra | os tiles GLB carregam, sem prefabs, GPS nem IA do Extra |

[Certo] E0: o caminho A faz o conteúdo Extra **degradar** sem o loader, em vez de não abrir. Isso contraria a D10 ao
pé da letra ("só roda com o PBSLoader"); ver P5. [Certo] E0c: um ônibus sem modelo não quebra; nasce invisível, com física, sem erro no log. O `.ini` sempre aponta
para um GLB válido, e o `doctor` confere.

## 14. Orçamentos (metas iniciais, a medir no lab)

| Módulo | Thread principal | Outro |
|---|---|---|
| Rig de um ônibus | ≤ 0,3 ms | sem alocação por quadro |
| Telas | ≤ 0,2 ms | só redesenha quando muda |
| Lua | ≤ 0,2 ms por pacote | orçamento de instruções |
| GPS | ≤ 0,2 ms | recálculo de rota fora do quadro crítico |
| Tráfego | ≤ 1,0 ms | simulação na thread de trabalho |
| Prefabs | — | chamadas de desenho de um tile Extra ≤ as do tile clássico equivalente |

[Suposição] Os números são metas de partida. A E0 mede a folga real com o bench do `lab`.

## 15. Etapas

Cada etapa termina com revisão do Crivo, relatório ao usuário e parada. A próxima só começa quando ele mandar.

**Ordem decidida pelo usuário em 2026-11-21: o ônibus primeiro, completo.** Tudo do Extra funciona sem o BG3: o BG3
só melhora luz e visual, e é ele que se adapta ao Extra (7.10), nunca o contrário.
1. E1b: materiais (em fechamento).
2. E2 ampliada: painel vivo (sinais, rig, telas, botões, Lua, sons) **mais luzes reais** (faróis, lanternas, salão)
   **e retrovisores** que refletem a rua. Luzes e espelhos ainda não têm desenho próprio: entram no plano da E2.
3. Depois do 1 e 2, ainda no ônibus: física própria (E6) e interior com LOD/impostor.
4. Só então mapa, grafo e tráfego (E3, E4, E5).

| Etapa | Entrega | Donos |
|---|---|---|
| **E0** Reconhecimento | spawn do `.ini`, Piglet, tiles, MEPAI/`disableNativeTraffic`, seleção, runtime (.NET, thread, P/Invoke), resposta da câmera (tonemapper, exposição, sol e céu do Enviro), custo de sonda fatiada. Relatório em `saida/fase-extra-E0.md` | Escafandro |
| **E1** Pacote + modelo + material | `pacote.toml`, GLB, `materiais.toml`, shaders, carregador tolerante, cache, hot reload, `extra doctor`, plugin mínimo (exportar), sondas e SH próprios, modo de validação, carta de referência. Meta: um ônibus Extra no chassi clássico, com a carta igual à do Blender | Ferrolho, Aquarela, Crivo, recruta do plugin |
| **E2** Sinais + rig + Lua | `Sinais`, `rig.toml`, telas, interação, Lua, inspetor, painel de rig do plugin | Ferrolho, Vitral, recruta do plugin |
| **E3** Mapa + prefabs | tiles GLB, bibliotecas, instâncias, LOD, impostor, ferramentas de mapa do plugin | Ferrolho, Aquarela, recruta do plugin |
| **E4** Grafo + GPS + linhas | grafo, importador clássico, GPS, linhas, `ProximaParada` exata | Ferrolho, Vitral |
| **E5** Tráfego | IA sobre o grafo, semáforos, bibliotecas de veículos | Pendulo, Ferrolho |
| **E6** Física | bateria de manobras no VPP (Lab do BetterPhysics), etiqueta "parâmetro" ou "limite do modelo", e então `fisica.toml` sobre o VPP ou motor próprio só para ônibus Extra atrás de fachada neutra no SDK | Pendulo |

## 16. Tabela de consenso

| Tema | Opções | Escolha | Motivo |
|---|---|---|---|
| Formato de modelo | FBX em runtime, AssetBundle, GLB | GLB | Importador e PBR já no jogo; sem Unity para o criador; padrão aberto |
| Configuração | JSON, YAML, INI, formato próprio, TOML | TOML | Parece o `.ini` que a comunidade conhece; comentários; parsers prontos (Tomlyn, `tomllib`) |
| Lógica sem DLL | só expressões, Lua, JavaScript | expressões + Lua | MoonSharp é C# puro com sandbox; JS embutido é pesado |
| Onde mora o runtime | dentro da Utils, assembly próprio | assembly próprio | tamanho e versão independentes do SDK |
| Shaders de material | no BG3, fonte compartilhada, do zero no Extra | do zero no Extra | cenário só com Common + Extra (D11) |
| Reflexos | depender de mod de gráficos, sonda própria do conteúdo | sonda própria | a sonda global do jogo sai preta; sem ela o PBR fica escuro |
| GPS | polilinha do autor, rota no grafo | rota no grafo | mesmo grafo do tráfego; desvio e próxima parada exata |
| Tráfego | estender o MEPAI, IA nova | IA nova no mapa Extra | o MEPAI depende de splines desenhadas à mão; o grafo dá prioridade e semáforo por faixa |
| VPP | trocar já, manter, decidir por medida | decidir por medida na E6 | troca às cegas pode repetir o problema se a causa for parâmetro |

## 17. Em aberto

Nada. P1 a P5 viraram D12 a D17 (o usuário delegou a escolha ao Maestro em 2026-11-19).

## 18. Resultado da E0 (2026-11-19)

Relatório completo: `L:\pbs_dump\saida\fase-extra-E0.md` (Escafandro). A evidência é o disassembly do
`GameAssembly.dll` + dump, e nada foi confirmado em execução.

| Pergunta | Resposta | Efeito no desenho |
|---|---|---|
| Spawn do ônibus | [Certo] `LoadBusModV1` lê `part{N}_gltf` e chama `CarregaGLB.CarregaModelo` → Piglet. Peças ligadas pelo nome do nó. `LoadBusModV1` é inlined em `CarregaBusAgora.MoveNext` (Postfix nele não dispara) | Caminho A (0.1). O plugin de Blender dá os nomes do jogo (`_wheel_fl_`, `_ldoor_1x1_`, `_steering_wheel_`...) a partir de marcas semânticas, e o criador não decora a convenção |
| Ganchos | [Certo] Hookáveis: `MEPControlesBus.Start` (veículo pronto), `CarregaGLB.CarregaModelo` (Prefix troca o caminho), `CarregaGLB.OnComplete` (Postfix no modelo importado), `CarregaGLB.Fudeu` (falha) | Pedido à Utils (Ferrolho): `Carregar.Modelo` aceitar `.glb` e gancho `ModeloGlbCarregou(GameObject)` sobre o `OnComplete` |
| Ordem dos materiais | [Certo] Depois do import, o jogo roda `AjeitaShadersMateriais` e `AjeitaSkin` | Os materiais do Extra entram **depois** do spawn (`Sdk.VeiculoTrocou`), não no `OnComplete` |
| Texturas | [Certo] Piglet sem Draco/KTX2, importa PNG/JPG | Prefix em `CarregaModelo` aponta para o GLB sem imagens do cache; o Extra põe as texturas BC7/BC5 depois |
| Piglet | [Certo] `GetImportTask` é IEnumerator por quadro; animação Legacy/Mecanim, skins e morph existem. [Suposição] o Piglet preserva o nome do nó. E0b: os 9 shaders `Piglet/*` estão no build (`resources.assets`) | Teste no jogo antes da E1 (E0c) |
| Tiles | [Certo] `GerenciaModMapa1` abre `tiles/*.glb`; `MepGridManager` ativa por distância | Seção 8 |
| Tráfego | [Certo] Ver 10 (convivência). `_gps_` é desenho, não grafo; o grafo vem dos caminhos `from_3d` | Importador (9.2) lê `aivehicles/` + nós `from_3d` |
| Seleção | [Certo] Lista só nomes de `*.ini` (`buses/`) e `*.map.txt` (`maps/`); preview pelo `.ini` | Conteúdo Extra aparece na lista sem gancho; a Interface pode marcar "Extra" |
| Runtime | [Certo] alvo net6.0. [Provável] Thread e P/Invoke seguros fora da Unity | Seções 10 e 6.4 |

**E0b (feita):** resposta de câmera pelo Beautify (ACES, exposição fixa, bloom 0,2/0,75); PPv2 desligado no Ultra;
ambiente Flat 0,751; sol 1,504; os 9 `Piglet/*` no build. Detalhes na 7.6 e na 7.7 e na seção 7 do relatório.

**E0c (feita, Ferrolho, cenário D11 em `L:\pbsu`; relatório `L:\pbs_dump\saida\fase-extra-E0c.md`):**

| Item | Resultado | Efeito |
|---|---|---|
| Nomes de nó | [Certo] O Piglet preserva. Mas a posição sai com o **Z invertido**: o exportador tem de gravar Z = −Z(Unity), senão as peças ficam até 5 m fora do pivô | O `extra build` converte. [Certo] E1a: a conversão certa é **rotação de 180° em Y**, não espelho: um GLB padrão (frente em +Z) chega de ré, e espelhar só o Z trocaria esquerda e direita. Ver 20 |
| Rodas, porta, ponteiro | [Certo] Rodas esterçam e rolam, `_rdoor_1x1_` abre, ponteiro `_speed_` funciona | Caminho A confirmado (D12) |
| Volante | [Certo] Ligado, mas `VolanteQueGira` não girou no ônibus de teste (no Torino gira). Causa em aberto | Investigar no começo da E1 |
| Modelo ausente | [Certo] Não quebra: o jogo checa `File.Exists`, e o ônibus nasce invisível com física, sem erro no log | Corrige a suposição da seção 13. O `doctor` e o carregador avisam |
| Shaders Piglet | [Certo] Os 9 existem | — |
| Ganchos | [Certo] `ModeloGlbPedido` e `ModeloGlbCarregou` disparam no ônibus, no tile `.glb` e no `Midia`; trocar o caminho funciona | Utils 2.1.0 (só adições), revisada pelo Crivo, sem commit. As 5 correções do Crivo compilam, mas **não foram testadas no jogo** |
| Câmera | [Certo] Qualidade 4 (Very High): HDR, deferred, Beautify ligado com ACES, bloom ligado | Confirma a E0b também abaixo do Ultra |
| Sonda | [Certo] 128 px, refresh a cada quadro, uma face por quadro: **+1,2 ms por quadro** (GraficosLab, sem vsync). CCS não medido | Acima de qualquer orçamento da seção 14. Ver 19.3 |

## 19. Plano da E1

### 19.1 Divisão

A E1 é grande. Ela vira duas etapas, cada uma com parada para o usuário.

| Etapa | Entrega | Pronto quando |
|---|---|---|
| **E1a Pacote e carga** | `PBSLoaderExtra` (assembly, modo dev), `pacote.toml`, carregador TOML tolerante (4.4), `extra build` (gera `.ini`/`models`/`wheels1`/`engine1auto`/portas, GLB sem imagens, BC7/BC5, conversão de Z), cache por SHA-256, troca de caminho no `ModeloGlbPedido`, texturas aplicadas depois do spawn, hot reload, `extra doctor` (primeira versão), **protocolo de lab neutro** dentro do modo dev do Extra (hora, clima, câmera, quadros, fps, bench), reteste da Utils 2.1.0 no jogo, causa do volante | Um ônibus Extra feito só com o `extra build` roda no CCS (linha 9166 10) com rodas, portas, volante e texturas comprimidas; erro de TOML aparece com linha e não derruba o ônibus |
| **E1b Material** | Shaders do Extra (padrão, pintura com verniz, vidro, emissivo, plástico), `materiais.toml`, sondas e SH próprios (7.6), modo de validação, carta de referência, constante de unidade por nit, plugin de Blender mínimo (exportar com Z convertido, materiais, nomes do jogo a partir de marcas) | A carta de referência no jogo bate com o Blender (mesmo HDRI); sondas dentro do orçamento no CCS |

### 19.1b Mapa de teste (usuário, 2026-11-20)

- **Todo teste do Extra roda no mapa GraficosLab.**
- **Exceção:** a medida final de custo de cada etapa (ms e chamadas de desenho contra a seção 14 e a 19.3) roda uma vez
  num mapa pesado (CCS, linha 9166 10). [Certo] O GraficosLab subestima o custo: a mesma sonda custou 1,2 ms nele e
  1,9 ms no CCS. As metas da seção 14 valem para o mapa pesado.

### 19.2 Donos

- Ferrolho: `PBSLoaderExtra`, `extra build`/`doctor` (no `ExtraCli`), lab neutro, Utils.
- Aquarela: shaders do Extra na E1b, em projeto Unity próprio do Extra (D11), sem tocar no BG3.
- Recruta novo (Sonnet), dono de `blender/pbsloader_extra`: entra na E1b.
- Crivo: revisão ao fim de cada etapa.
- Vitral: só os avisos de erro do carregador na Interface (E1a), pela API que já existe.

### 19.3 Orçamento da sonda

O 1,2 ms medido (GraficosLab) é o pior caso: refresh a cada quadro, para sempre. [Certo] E1a: no CCS, a mesma sonda custa
**~1,9 ms** (pares A-B-A sem vsync: +1,8, +2,3 e +1,6 ms sobre 15–17 ms). Proposta para a E1b:

- **Interior:** sonda no espaço do ônibus, assada **uma vez** no spawn e de novo só quando a hora andar mais de 30 min no
  jogo ou o clima mudar. O salão não muda; muda só a luz que entra.
- **Exterior:** refresh por script (`ViaScripting`), uma face a cada N quadros, disparado quando o ônibus anda mais de X m
  ou quando a hora ou o clima mudam; máscara de camadas só com céu, terreno e prédios; 64 ou 128 px conforme a qualidade.
- **Meta:** ≤ 0,3 ms em média e ≤ 1,5 ms de pico no CCS. Se não couber, a sonda exterior vira a do céu (sem cenário).

### 19.4 Riscos

- Nomes e Z invertido: se o plugin errar, a peça some do pivô. O `doctor` mede a distância das peças ao pivô.
- Ônibus invisível com modelo ausente: o jogo não reclama. O Extra avisa na tela no modo dev e no `doctor`.
- `lab.py` atual depende do BetterGraphics: as ferramentas de medida do Extra não podem chamar o lab antigo.

## 20. Resultado da E1a (2026-11-19)

Relatório: `L:\pbs_dump\saida\fase-extra-E1a.md`. Cenário D11 (só Utils, Interface e Extra), CCS, linha 9166 10.

| Tema | Resultado |
|---|---|
| Pronto | [Certo] O ônibus `PBSU Extra Teste`, feito só pelo `extra build`, roda no CCS: rodas rolam e esterçam, a porta abre e fecha, o volante gira, 6 texturas BC7/BC5 aplicadas. Um erro no `pacote.toml` aparece na tela com linha e sugestão, e o ônibus carrega |
| Frente | [Certo] O build gira o modelo 180° em Y (nós conjugados, vértices, normais, tangentes, animações e skins). A roda dianteira esquerda cai exatamente onde foi modelada. `[modelo] frente = "+z"` (padrão glTF) ou `"-z"` |
| Volante | [Certo] Não era o GLB nem a ligação (`transformVolante` é o `VolanteQueGira`). A `Conducao` do SDK escreve a direção no passo de física, e o `MEPControlesBus.Update` lê o `busSteer` depois de a entrada do jogador sobrescrever o canal. Corrigido na Utils 2.2.0 (Prefix em `AnimaPonteiros`). Com o jogador no volante, sempre funcionou |
| Colisão | [Certo] A caixa `[collision1]` não pode encostar no chão: com as rodas dentro dela, o ônibus se apoia na caixa e não anda. O build usa o modelo sem as rodas, começando 0,4 m acima do chão |
| Avisos | [Certo] A Utils limpa os Avisos quando o veículo troca; o Extra publica os do pacote depois do spawn |
| Materiais do Piglet | [Certo] Propriedades `_baseColorTexture`, `_metallicRoughnessTexture`, `_normalTexture`, `_occlusionTexture`, `_emissiveTexture`. O BC5 no `_normalTexture` funciona (frisos visíveis). O GLB sem imagens troca cada imagem por um PNG 1×1, para o Piglet montar o material com os mesmos encaixes |
| Ordem | [Certo] O SDK vê o veículo antes do `OnComplete` do Piglet; o Extra aplica as texturas depois do modelo carregado e de uma folga de 0,5 s |
| Foco | [Certo] Sem foco a Unity para o Update; no modo desenvolvedor o Extra liga `runInBackground` para o lab responder |


## 21. Plano da E2 (2026-11-21)

Escopo decidido pelo usuário (seção 15): painel vivo **mais** luzes reais **mais** retrovisores. Tudo funciona sem o BG3.
Reconhecimento: `saida/fase-extra-E2-recon-jogo.md` (Escafandro) e `saida/fase-extra-E2-recon-custo.md` (Aquarela).

### 21.1 O que o reconhecimento decidiu

- [Certo] **Retrovisor é o item caro.** Cada render de câmera custa de 2,5 a 4 ms no CCS (limitado pela CPU), quase sem
  depender da resolução. Luz real custa de 0,2 a 1,4 ms e não cresce de 2 para 8 luzes.
- [Certo] **Num ônibus Extra, as 4 câmeras de espelho do jogo rodam à toa** (~0,8 render por quadro, sem espelho para
  mostrar a imagem). Desligá-las poupa 1,71 ms.
- **Decisão do usuário (2026-11-21): retrovisor no ritmo do jogo.** Padrão: esquerdo a cada 2 quadros, os demais a cada
  3, sem sombra na câmera do espelho, `farClip` 60 m, RT 256x512, parados fora da vista do motorista. Menu da
  Interface: desligado / igual ao jogo / fluido (1 render por quadro). Medido com 1 render por quadro: +1,39 ms sobre o
  clássico; [Provável] no ritmo do jogo, perto de zero.
- [Certo] O painel do jogo já fornece velocidade, rpm, setas, pisca-alerta, farol, bateria, freios, ré, parada
  solicitada, portas e ar-condicionado. Combustível, pressão de ar, odômetro e temperatura vêm do SDK.
- Halo dos postes: alarme falso (o halo continua aceso com 0, 4 e 8 luzes do Extra).

### 21.2 Divisão

| Etapa | Entrega | Pronto quando |
|---|---|---|
| **E2a Sinais e rig** | `Sinais` na Utils (5.1), compilador de expressões (5.2), `rig.toml` com `ponteiros`, `luzes` (só emissivo e objeto), `visiveis`, `materiais`, `clipes`, `partes`; volante e ponteiros pelos nós já marcados no plugin; inspetor de sinais no modo dev; painel de rig no plugin; `doctor` valida sinal e nó | No ônibus real, velocímetro, conta-giros, volante, setas, freio, ré e farol seguem o jogo; rig ≤ 0,3 ms no CCS, sem alocação por quadro |
| **E2b Luzes reais e retrovisores** | `luzes` com `real` (spot/point, sombra só nos faróis, dura 512, até 8 por ônibus do jogador, nenhuma em ônibus de IA); retrovisores do Extra no ritmo do jogo; desligar as câmeras de espelho do jogo no ônibus Extra e devolver o estado ao sair; opção no menu da Interface; marca de espelho no plugin | Custo sobre o ônibus clássico ≤ 0,7 ms no CCS (ruído da medida) no padrão; nada do cenário some; as regras da 21.3 respeitadas |
| **E2c Telas, interação, sons e Lua** | `telas` (7 segmentos, dot-matrix, LCD), `botoes` com collider e cursor (6.3), `sons`, Lua (MoonSharp) com sandbox | Letreiro e odômetro do ônibus real funcionam; botão clicável liga o farol; Lua ≤ 0,2 ms por pacote; revisão de segurança do sandbox |

A E2a vem antes porque E2b e E2c se apoiam nos sinais. E2b e E2c podem andar em paralelo depois dela.

### 21.3 Regras do jogo que o Extra respeita (Escafandro)

- Luz real do Extra obedece a `MepMobileControls.TemLuzReal`, `usarLuzLeveNoBusao`, às preferências `luzRealFarois`,
  `luzRealInternas` e `luzRealPortas`, e a `ForcarDesligarTodasLuzesAgora`.
- Quando o FPS cai, o gerente do jogo (`FPSDisplayNovo.VeSeTahBaixosFPSPraLimitarRecursos`) desliga luz real e sombra.
  O Extra segue esse gerente; não cria outro.
- Estado de luz do ônibus: `Mep.MEPControlesBus` (farol alto e baixo, `luzesDoBusao`, `ProcessaLuzesRapidas`). Os
  sinais `luzes.*` leem dali pela fachada do SDK.
- Critério de pronto de toda a E2: **um ônibus Extra não apaga nem muda nada do cenário.**

### 21.4 Donos

- Ferrolho: `Sinais` (Utils), rig e expressões no `PBSLoaderExtra`, Lua, retrovisores (C#), `doctor`.
- Aquarela: luzes reais (shader e custo), material de espelho e de tela, medida final de custo.
- Cinzel: painel de rig no plugin (sinal, curva, eixo; marca de espelho, luz e tela).
- Vitral: opção de retrovisor no menu da Interface (E2b), pela API que já existe.
- Escafandro: só leitura, sob pedido (rpm no VPP, espelhos no modo mobile).
- Crivo: revisão ao fim de cada subetapa, e revisão de segurança do Lua na E2c.

### 21.5 Riscos

- **Clipes do Blender:** [Certo] E2a passo 1 (Ferrolho): o Piglet importa animação de GLB no jogo, como `Animation`
  legacy com um clipe por action e a `Static Pose` de repouso. Tocar por tempo (`normalizedTime`, `speed` 0, `Sample()`)
  funciona. Os clipes vêm do GLB; não há curva própria no `rig.toml`. O plugin exportava com `export_animations` desligado.
- **rpm:** o índice exato no VPP ainda não foi lido (lacuna do Escafandro).
- **Espelhos no modo mobile:** os valores de `AtualizaEspelhosMobile` não foram lidos.
- **Lua:** é código de terceiros rodando no jogo. Sandbox sem IO, sem reflexão, com orçamento de instruções; sem isso,
  a E2c não fecha.

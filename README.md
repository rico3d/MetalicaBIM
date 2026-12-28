# MetalicaBIM

Aplicativo desktop offline para modelagem estrutural em aço, inspirado no fluxo de trabalho do Tekla Structures. Construído inteiramente em **C#** (.NET 10 + WPF), em etapas.

## Marco atual — v0.5.0

**Grade 2D/3D com níveis + vigas e colunas Gerdau + vistas criadas pela grade com profundidade e linhas de nível.**

### Grade
- Definição de eixos X e Y: rótulo inicial (numérico ou alfabético), quantidade (1–200) e espaçamento em mm.
- **Níveis (Z):** elevação base (padrão `0` mm), espaçamento entre níveis (padrão `3000` mm) e quantidade (padrão `2`). Geram `N0`, `N1`, ... (ex.: `N0 = 0 mm`, `N1 = 3000 mm`).
- Geração no núcleo (`MetalicaBIM.Core`), independente da UI.
- **Planta (2D):** eixos, bolhas de rótulo, zoom, pan e enquadramento.
- **Visualizar 3D:** câmera ortográfica isométrica com órbita, pan, zoom, bolhas de rótulo e indicador X/Y/Z.
- Atalhos globais: **Ctrl+1** (Planta), **Ctrl+2** (Visualizar 3D) e **F3** (alterna entre Planta e 3D).

### Modelagem — vigas e colunas
- **Catálogo Gerdau W/HP:** 108 perfis laminados (100 W + 8 HP) da tabela de bitolas 08/25, com designação, massa e dimensões `d`, `bf`, `tw`, `tf`. Fonte: Gerdau, *Perfil Estrutural – Informações Técnicas*.
- **Aba Coluna:** perfil, cruzamento da grade (eixo X e eixo Y), base e topo Z (mm). Coluna vertical com seção I real (alma paralela a X, mesa paralela a Y).
- **Aba Viga:** perfil, cruzamentos "De" e "Até", topo Z (mm). Viga horizontal em qualquer direção entre cruzamentos (ortogonal ou diagonal).
- **Marcas automáticas provisórias:** `C1`, `C2`... e `V1`, `V2`...
- As peças aparecem em 3D e na planta (pegada + marca). Ao criar uma peça, a vista muda automaticamente para 3D.
- **Aba Modelo:** resumo, lista de peças e **Limpar modelo** (mantém grade e vistas).

### Vistas pela grade (com profundidade)
- **Aba Vistas:**
  - Campo **Profundidade das plantas de níveis (mm)** (padrão `500`): cada planta de nível mostra as peças cuja faixa em Z intercepta **±D mm** ao redor da elevação do nível (vigas e colunas); peças fora ficam ocultas.
  - Campo **Profundidade das elevações (mm)** (padrão `3000`): cada elevação mostra as peças dentro de **±D mm** ao redor do plano do eixo; peças fora dessa faixa ficam ocultas.
  - Botão **Criar vistas pela grade**: gera **Planta (geral) + uma Planta para cada nível + uma elevação para cada eixo X + uma elevação para cada eixo Y**. Ex.: grade 4 × 3 com 2 níveis → 10 vistas (`Planta`, `Planta N0`, `Planta N1`, `Elevação 1`…`Elevação 4`, `Elevação A`…`Elevação C`). Se rótulos X e Y colidirem, os nomes das elevações incluem a direção (`Elevação X 1`, `Elevação Y 1`). A primeira vista gerada (`Planta N0`, quando há níveis) fica ativa após o comando.
  - **Plantas de nível:** usam a mesma projeção em planta e a mesma grade; a vista é filtrada pela profundidade em Z ao redor do nível. No modo viga, a planta de nível usa a **elevação do próprio nível** como plano de captura Z (o campo “Plano Z na Planta” fica desabilitado e vale apenas para a Planta geral).
  - **Profundidade da vista ativa:** permite alterar a profundidade de uma planta de nível ou elevação específica (botão **Aplicar** ou **Enter** no campo), sem afetar as demais; o chip mostra nível/eixo e profundidade (ex.: `PLANTA N1 · NÍVEL +3,00 m · PROF. ±500 mm`).
  - **Remover vistas geradas:** remove as plantas de níveis e as elevações e mantém Planta geral, 3D, grade e modelo.
- **Abas de vistas** acima do viewport: `Planta`, elevações geradas e `Visualizar 3D`. Quando há muitas abas, a barra rola horizontalmente (roda do mouse sobre as abas ou barra de rolagem).
- **Elevações:** projeção ortográfica no plano do eixo (elevação de eixo X: horizontal = Y; elevação de eixo Y: horizontal = X; vertical = Z), linha de base em Z = 0, eixos perpendiculares com bolhas, vigas e colunas filtradas pela profundidade, zoom/pan/duplo clique/**Enquadrar**.
- **Linhas horizontais de nível:** cada elevação exibe uma linha horizontal verde em cada nível da grade (`N0`, `N1`, ...) atravessando a vista, com etiqueta à direita no formato `N1 · +3,00 m`. Os níveis sempre aparecem (independentemente da profundidade) e participam do enquadramento vertical da elevação; a legenda inferior é oculta nas elevações para não cobrir as bolhas/etiquetas.
- O chip no canto do viewport mostra a vista ativa, direção do eixo e profundidade (ex.: `ELEVAÇÃO A · EIXO Y · PROF. ±3000 mm`).
- Ao gerar uma nova grade ou usar **Limpar grade**, as elevações antigas são removidas (são recriadas pelo comando). **Limpar grade** remove grade, vistas geradas e modelo.

### Fora do escopo por enquanto
Escadas, conexões/componentes paramétricos, armaduras, numeração automática completa, desenhos/extração, persistência em arquivo, conexões de rede.

## Estrutura

```
MetalicaBIM.slnx
src/
  MetalicaBIM.Core/              # domínio puro, sem dependência de UI
    Grid/                        # grade, eixos, níveis, geração e expansão de rótulos
    Profiles/                    # SteelProfile e catálogo GerdauProfileCatalog (W/HP)
    Modeling/                    # Beam, Column e StructuralModel
    Views/                       # GridBasedView, GridViewKind e GridViewFactory
  MetalicaBIM.App/               # WPF
    Controls/                    # GridCanvas (planta), ElevationCanvas (elevações) e Grid3DView (3D)
    Rendering/                   # MeshFactory (caixas e perfis I 3D)
  MetalicaBIM.Web/               # Web (Blazor Interactive Server + Three.js)
    Components/Pages/Home.razor  # UI Blazor (painéis, abas, comandos)
    Viewer/                      # DTOs do viewer
    wwwroot/js/metalica-viewer.js# Bundle TypeScript + Three.js (gerado)
web/
  viewer/                        # Fontes TypeScript do viewer (Three.js + Canvas 2D)
```

## Como executar

Pré-requisito: .NET SDK 10 (Windows).

```powershell
dotnet build .\MetalicaBIM.slnx
dotnet run --project .\src\MetalicaBIM.App\MetalicaBIM.App.csproj
```

Para abrir direto (versão publicada, requer .NET 10 Desktop Runtime):

```powershell
.\dist\MetalicaBIM.exe
```

## Versão Web (spike) — Blazor + TypeScript + Three.js

A versão web reaproveita `MetalicaBIM.Core` no servidor Blazor (Interactive Server) e move os visualizadores para TypeScript + Three.js (3D) e Canvas 2D (planta/elevações). Tudo roda localmente, sem CDN nem dependência de internet.

- `src/MetalicaBIM.Web`: Blazor Web App (.NET 10, Interactive Server).
- `web/viewer`: fontes TypeScript; o bundle gerado fica em `src/MetalicaBIM.Web/wwwroot/js/metalica-viewer.js` (Three.js empacotado).
- Recursos portados: grade com níveis, catálogo Gerdau (108 perfis), colunas e vigas, vistas pela grade (planta + elevações) com profundidade, linhas horizontais de níveis, abas de vistas, 3D com órbita/pan/zoom/enquadramento e painel Modelo.
- **Editar grade:** botão na aba Grade abre um editor para modificar rótulos e posições de cada eixo X/Y, rótulos e elevações dos níveis, adicionar/remover linhas e aplicar com validação (rótulos/posições únicos, ao menos um eixo por direção e um nível). As elevações existentes são regeneradas preservando a profundidade por eixo; as peças permanecem nas coordenadas atuais.
- **Card global de snaps (botão `Snaps` na barra superior):** abre/fecha um card separado com os snaps ativos — `Nó` (interseção da grade), `Midpoint` (entre nós adjacentes), `Nearest` (qualquer ponto da linha de eixo/nível) e `Free` (qualquer lugar). Os estados ficam **memorizados** (em memória e em `localStorage`, preservados ao ocultar/reabrir o card e ao recarregar a página) e são compartilhados por vigas e futuros comandos de captura de pontos. O botão mostra a quantidade de snaps ativos. Alterações no card valem imediatamente, inclusive durante uma captura em andamento; pelo menos um snap deve estar ativo para o modo viga armar.
- **Viga — modo corrente por cliques (em qualquer vista):** a aba **Viga** é o comando de criação de vigas por cliques; não há formulário alternativo (De/Até/Topo Z). Ao abrir a aba Viga o modo de captura é **armado automaticamente** na vista ativa. Escolha o **Perfil Gerdau** e, na Planta, o **Plano Z na Planta (mm)**. O primeiro clique define o ponto inicial e o segundo o ponto final; a viga é criada com pontos 3D (horizontais ou inclinadas), **a vista permanece a mesma** e o **modo continua armado para a próxima viga**.
  - Marcadores, destaque do snap sob o cursor, linha de pré-visualização e comprimento 3D em tempo real. `Esc` ou **Limpar ponto inicial** limpa o ponto inicial sem sair do modo; trocar de aba lateral desarma o modo (ao voltar para Viga ele é rearmado); trocar de vista com a aba Viga aberta rearma o modo na nova vista; clicar de novo na aba Viga não reinicia a captura em andamento.
  - **Planos de trabalho:** a aplicação sempre pega pontos no plano da vista ativa — Planta geral: plano horizontal Z = Plano Z na Planta (coordenadas X,Y); Planta de nível: plano horizontal Z = elevação do nível; Elevações: plano do eixo (Elevação de eixo X → X constante, coordenadas Y,Z; Elevação de eixo Y → Y constante, coordenadas X,Z). **Em 3D há liberdade:** os snaps são 3D (nós/midpoints/linhas da grade em Z = 0) e o `Free` devolve um ponto 3D no plano paralelo à tela passando pelo alvo da câmera.
  - A criação de colunas e as demais vistas continuam sem troca automática de vista.
- Estado em memória por circuito (persistência ainda não implementada).

### Executar a versão web
```powershell
cd web\viewer
npm install
npm run build
cd ..\..
dotnet run --project .\src\MetalicaBIM.Web --urls http://localhost:5265
```
Abra `http://localhost:5265`. Após alterar arquivos TypeScript, rode `npm run build` (e `npm run typecheck` para checar tipos) em `web/viewer`.

## Notas de modelagem
- O topo da seção da viga e o topo da seção da coluna ficam nas elevações informadas (`Topo Z`); a viga se estende para baixo a partir do topo.
- A viga começa e termina nos pontos informados, sem encurtamento automático para encaixe em coluna.
- A profundidade das elevações é aplicada pelo envelope da peça (pegada em planta) contra a faixa ±D do plano do eixo; não há corte parcial da peça.
- Os dados de perfis são de referência para modelagem; confirme dimensões críticas no catálogo vigente do fabricante antes de uso em projeto.

## Próximos passos
1. Escadas e outros elementos.
2. Orientação de coluna (rotação da seção) e ajustes de extremidade.
3. Persistência do modelo em arquivo local.
4. Numeração automática com regras e marcas de conjunto.
5. Desenhos e extração.

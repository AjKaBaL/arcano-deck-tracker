# Arcano Deck Tracker

*[Read in English](README.md)*

Rastreador de decks nativo para Windows (.NET 10 + WPF) para Hearthstone. Ele desenha um overlay por cima do jogo, calcula o seu dano no turno, sugere jogadas e guarda o histórico de partidas. Não acompanha Campos de Batalha nem Mercenários.

![Overlay](docs/overlay.png)

## O que ele faz

### Overlay no jogo
- **Seu deck** (direita): as cartas que ainda estão no deck, com a chance de comprar cada uma.
- **Oponente** (esquerda): as cartas que ele jogou, quantas tem na mão e no deck, e os segredos ativos.
- **Selos na mão do oponente**: um selo na ponta de cada carta. Mostra o turno em que a carta foi comprada, A Moeda, cartas que você já conhece, cartas criadas por efeitos e cartas trocadas no mulligan. Os selos acompanham a mão enquanto ela enche e esvazia.
- Os painéis não capturam cliques e somem quando o jogo não está na frente.
- Cada painel tem o próprio tamanho.
- **Modo de ajuste** (`Ctrl+Shift+E`): arraste os painéis e os selos para onde quiser.
- **`Ctrl+Shift+A`** mostra ou esconde o overlay de qualquer lugar.

### Assistente
- **Previsão de dano**: o dano que você consegue causar no herói inimigo neste turno, separado em tabuleiro e mão. Avisa **LETAL** e mostra a ordem das jogadas. Considera:
  - Provocar, inclusive com Escudo Divino, Renascer, Evasivo e Imune;
  - Fúria dos Ventos, ataques extras, Avanço e Investida;
  - Dano Mágico, armas, o Poder Heroico, a mana e A Moeda;
  - lacaios congelados e cartas travadas na mão.
- **Ameaça do oponente**: quanto dano o campo dele pode te causar no turno dele.
- **Dicas de jogada**: trocas vantajosas, a combinação de cartas que aproveita melhor a mana, dicas de mulligan e quando usar o Poder Heroico. Uma carta travada até você jogar outra entra no plano depois dessa outra carta.
- **Eliminação de segredos**: quando você joga um lacaio, lança um feitiço, ataca ou usa o Poder Heroico e o segredo escondido não dispara, os segredos desse tipo são descartados.
- **Previsão do deck do oponente**: as cartas que ele já mostrou são comparadas com os decks de oponentes das suas partidas anteriores. Se algum bater, o overlay lista as cartas que ainda podem vir.

### Aplicativo
- Os decks são importados sozinhos do jogo. Também dá para colar códigos de deck e ver a curva de mana e o custo em pó.
- **Estatísticas por deck**: uma pizza das classes que você enfrentou, um anel com a média de vitórias, uma barra de vitórias contra cada classe e as suas últimas 10 partidas. Em cada uma dessas partidas dá para **copiar o deck do oponente** (as cartas que ele mostrou) como código de deck.
- **Os dados das cartas acompanham os patches** pelo [HearthstoneJSON](https://hearthstonejson.com). Cartas novas, buffs, nerfs e textos alterados aparecem em *Novidades* sem precisar de uma versão nova. Também avisa quando o Hearthstone Deck Tracker original atualiza.
- Roda na bandeja do sistema e pode iniciar com o Windows.

| Estatísticas do deck | Configurações |
| --- | --- |
| ![Estatísticas](docs/page-decks-stats.png) | ![Configurações](docs/page-settings.png) |

Ele só lê os arquivos de registro que o próprio Hearthstone escreve (`Power.log`, `Decks.log`) e os ativa em `%LOCALAPPDATA%\Blizzard\Hearthstone\log.config` se for preciso. Não mexe na memória nem nos arquivos do jogo.

## Instalação

Baixe o `Arcano-win-x64.zip` da versão mais recente, descompacte onde quiser e abra o `Arcano.exe`. Ele já vem com tudo o que precisa, então não é preciso instalar mais nada. Os seus dados ficam em `%LOCALAPPDATA%\Arcano`.

## Compilar

```powershell
dotnet test tests/Arcano.Tests
dotnet publish src/Arcano.App -c Release -r win-x64 --self-contained true -o publish
```

## Licença

[MIT](LICENSE) © AjKaBaL. A licença vale só para este código; os dados e as artes das cartas vêm do HearthstoneJSON durante o uso.

## Créditos

Projeto pessoal de AjKaBaL, compartilhado para ajudar quem teve uma ideia parecida. Dados e artes das cartas: HearthstoneJSON. Hearthstone é marca registrada da Blizzard Entertainment.

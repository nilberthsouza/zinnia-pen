# Zinnia Pen

Driver alternativo, leve e de tema escuro para a mesa digitalizadora **Zinnia** (Pichau), baseada no chip 10moons (`USB 08F2:6811`). Substitui o programa que acompanha a mesa e **não precisa de permissão de administrador**.

> Projeto não oficial, sem vínculo com a Pichau, a Zinnia ou a 10moons. Testado em uma única mesa, no Windows 11.

## Telas

| Caneta | Botões |
|---|---|
| ![Aba Caneta](docs/caneta.png) | ![Aba Botões](docs/botoes.png) |

![Aba Geral](docs/geral.png)

## Recursos

- Coloca a mesa no modo de área completa assim que ela é conectada
- Fica na bandeja do Windows e inicia junto com o sistema
- Se for desativado ou fechado, volta ativado na próxima inicialização
- Sensibilidade do movimento e da pressão, força mínima para clicar e suavização
- Pressão da caneta nos programas de desenho (Windows Ink), ou modo mouse comum
- 8 botões da mesa e 2 da caneta configuráveis, com gravação de atalhos
- Calibração de orientação em dois toques e escolha de monitor

## Como compilar e instalar

Não precisa instalar nada: o script usa o compilador C# do .NET Framework 4.x, que já vem no Windows (64 bits).

```powershell
git clone https://github.com/nilberthsouza/zinnia-pen.git
```

```powershell
cd zinnia-pen
```

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

O programa é instalado em `%LOCALAPPDATA%\Programs\ZinniaPen`, ganha um atalho no menu Iniciar e é aberto em seguida.

Se o programa original da mesa estiver instalado ("Tablet gráfico"), desinstale-o: os dois disputam o cursor.

## Limitações

- Por não rodar como administrador, a caneta não age sobre janelas abertas como administrador.
- A faixa de pressão e a ordem dos botões foram medidas em uma mesa. Se a sua for diferente, use **Botões → Identificar botões**.

## Desinstalar

1. Em **Geral**, desligue *Iniciar com o Windows* e saia pelo menu da bandeja.
2. Apague `%LOCALAPPDATA%\Programs\ZinniaPen`, `%APPDATA%\ZinniaPen` e o atalho *Zinnia Pen* do menu Iniciar.

## Como funciona

A mesa liga em um modo de área reduzida (pensado para celular). O app envia um *HID feature report* que ativa a área completa, lê os relatórios da interface proprietária e gera a entrada de caneta, mouse e teclado pela API do Windows.

| Arquivo | Papel |
|---|---|
| `src/Device.cs` | Encontra a mesa, ativa o modo e reconecta |
| `src/Protocol.cs` | Formato dos relatórios da mesa |
| `src/Engine.cs` | Mapeamento, pressão e botões |
| `src/Output.cs` | Entrada de mouse, teclado e caneta |
| `src/MainWindow.*` | Interface |

O comando de área completa vem do trabalho da comunidade em drivers para o mesmo chip, como o [Tablet-VINSA-1060-Plus-Linux-Driver](https://github.com/feveal/Tablet-VINSA-1060-Plus-Linux-Driver) e o [10moons-driver-vin1060plus](https://github.com/f-caro/10moons-driver-vin1060plus).

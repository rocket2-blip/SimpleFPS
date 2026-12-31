# SimpleFPS

Contador de FPS e captura de tela portátil para Windows 10 e 11 (x64), escrito em C# com Windows Forms. Requer .NET Framework 4.8.

## Como usar

Baixe [SimpleFPS-2.1.2.zip](https://github.com/rocket2-blip/SimpleFPS/releases/download/v2.1.2/SimpleFPS-2.1.2.zip) na seção Releases, extraia a pasta e abra `SimpleFPS.exe`. Escolha a cor e a posição do contador, a pasta de destino e o formato das capturas. Clique em **Salvar e minimizar**.

| Atalho padrão | Ação |
| --- | --- |
| F9 | Mostrar ou ocultar o contador e pausar a medição |
| F10 | Capturar a região visível da janela ativa |

Clique duas vezes no ícone perto do relógio para alterar os atalhos. O botão direito abre o diagnóstico e a opção de sair.

## Compatibilidade e privacidade

O SimpleFPS usa eventos ETW do DirectX e uma janela transparente. A medição pode exigir privilégios de administrador. O executável não tem assinatura digital. Confira a origem antes de executá-lo com privilégios elevados.

A taxa de apresentações do aplicativo pode diferir dos quadros vistos no monitor. Tela cheia exclusiva pode ocultar o contador. Se um jogo não for identificado, desmarque **Exibir FPS só em jogos detectados**. Vulkan e OpenGL sem DXGI não são cobertos.

As capturas ficam na pasta escolhida. Notificações e outras janelas sobre a área capturada podem aparecer no arquivo. O programa não envia telemetria.

## Compilar no Windows

Abra o Prompt de Comando na pasta do projeto e execute o comando abaixo.

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /codepage:65001 /target:winexe /win32icon:SimpleFPS.ico /platform:x64 /optimize+ /r:System.Drawing.dll /r:System.Windows.Forms.dll SimpleFPS.cs Painel.cs
```

Veja [LEIA-ME.txt](LEIA-ME.txt) para mais detalhes.

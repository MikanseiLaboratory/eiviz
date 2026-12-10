---
title: システム要件とサポートするハードウェア
description: eivizが必要とする環境とサポートするハードウェア
---

eivizの動作環境とサポートハードウェアの一覧です。

本ソフトウェアは、CPUからGPUメモリ（VRAM）への直接書き込みが可能なハードウェア構成を前提としています。WindowsのResizable BAR（ReBAR）、macOSのUnified Memory、LinuxのVulkan host-visible VRAMがこれに該当します。

## Windows

- OS: Windows 11（x64）※[Windows on ARMは未対応](https://github.com/MikanseiLaboratory/eiviz/issues/80)
- GPU: **Resizable BARが有効なディスクリートGPU**（内蔵GPU環境は非推奨）
  - AMD環境では「Smart Access Memory（SAM）」と表記されることがあります。
  - Windows 11 24H2以前の一部環境では、GPU upload heapsに対応していないため最適化が機能しない場合があります。

| GPUベンダー | 推奨要件 |
| --- | --- |
| NVIDIA | GeForce RTX 3000シリーズ以降 |
| AMD | Radeon RX 6000シリーズ以降 |
| Intel | Arc Aシリーズ（Alchemist）以降 |

Direct3D 12対応GPUであれば基本動作は可能ですが、快適な運用のため上記推奨環境での使用をお勧めします。

デスクトップキャプチャにはWindows 10 バージョン 2004（build 19041）以降とDX12レンダラーが必要です。macOSとLinuxでは利用できません。

## macOS

- OS: **macOS 14以降**
- 対応ハードウェア: **Apple Silicon（Mシリーズ）搭載Mac**
- Intel Macおよび外付けGPU（eGPU）は非対応です。

:::note
Apple M3 MacBook Air / macOS 27で検証しています。サポート対象はmacOS 14以降のApple Siliconです。Intel Macと外付けGPUは引き続き対象外です。macOSでも音声入力、RTMP出力、Replayの書き出しと性能測定を利用できます。macOSのDeckLink入出力は非対応です。DeckLinkを使う場合はWindowsを使用してください。macOS版ProモジュールはRTMP・Replay・ライセンスを提供します。詳細はリリースノートからリンクするGitHub Issueを参照してください。
:::

## Linux（実験的）

:::caution
現在開発中のため、要件や仕様は今後変更される可能性があります。
:::

以下の2点を満たす環境を対象としています。

1. **Vulkan Video**: 動画デコードやカメラ入力をGPU上で処理するためのハードウェア機能
2. **Vulkan host-visible VRAM**: CPUからVRAM領域への直接アクセス（WindowsのReBAR相当）

| GPU | 最小要件 | ドライバの目安 |
| --- | --- | --- |
| NVIDIA | GeForce RTX 3000シリーズ以降 | ドライバv535以降 |
| AMD | Radeon RX 6000シリーズ以降 | Mesa RADV |
| Intel | Arc Aシリーズ以降 | Mesa ANV |

同時利用の制約（エンコーダー本数、デコード資源、PCIe/メモリ帯域）は[ハードウェア固有の制約](./hardware-limits/)にまとめています。

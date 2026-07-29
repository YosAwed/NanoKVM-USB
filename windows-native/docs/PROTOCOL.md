# NanoKVM-USB serial protocol notes

既存Electron実装から確認した制御プロトコルです。シリアルの既定値は57,600bps、8 data bits、no parity、1 stop bit、flow controlなしです。

## Packet

| Offset | Size | Meaning |
|---:|---:|---|
| 0 | 1 | `0x57` |
| 1 | 1 | `0xAB` |
| 2 | 1 | Address（現在は`0x00`） |
| 3 | 1 | Command |
| 4 | 1 | Payload length |
| 5 | N | Payload |
| 5+N | 1 | 先頭からpayload末尾までの8-bit加算チェックサム |

ネイティブ版のdecoderは、ノイズ前置、分割受信、不正チェックサムを区別します。既存TypeScript版に見られるチェックサム範囲のoff-by-oneは修正しています。

## Commands used by the preview

| Command | Value | Payload |
|---|---:|---|
| GET_INFO | `0x01` | empty |
| SEND_KB_GENERAL_DATA | `0x02` | 8-byte boot keyboard report |
| SEND_MS_ABS_DATA | `0x04` | mode byte `0x02` + 6-byte absolute report |
| SEND_MS_REL_DATA | `0x05` | mode byte `0x01` + 4-byte relative report |

## Throughput

57,600bpsの8N1では実効上限は約5,760 bytes/sです。相対マウスpacketは11 bytesなので、理論上限は約523 packets/sです。OSのRaw Inputをそのまま送信すると1,000Hzマウスで上限を超えるため、ネイティブ版は4msごと（最大約250Hz）に移動量を集約します。

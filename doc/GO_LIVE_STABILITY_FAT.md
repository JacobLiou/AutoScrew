# 上线稳定性 FAT（精简）

面向 **ProductKey + 局域网模板**、已上线可用工位的抽检清单。不替代完整验收；假绿热修回归必须包含。

## 配置确认

- [ ] `UseSimulatedHardware=false`
- [ ] MesMode / ProductKey（非 Mock）
- [ ] `FeedFailureMode=None`
- [ ] `AutoChainNextScrew=true`
- [ ] MIMS fallback 关闭；LAN 根路径可写

## 作业主流程

| # | 场景 | 期望 |
|---|------|------|
| 1 | **假绿回归**：扫 SN 后不扣扳机 | 第 1 钉保持等待/进行中，**不变绿** |
| 2 | 正常扣扳机完成 | 设备 OK → 推进；设备 NG → NgLocked |
| 3 | AutoChain 连拧 | 本钉 OK 后自动进入下一钉等待扳机 |
| 4 | Reset / Park 中断周期 | 钉位回 Pending，可再拧 |
| 5 | 拧紧超时 / 通信失败 | MessageTips；钉位 Pending；可再拧 |
| 6 | 长时间无响应后 Reset（force-clear） | 界面可再开周期；必要时日志有 force reconnect |
| 7 | 周期进行中点「应用」设备连接 | 拒绝应用，不拆掉运行中客户端 |
| 8 | ProductKey 不可达 | 拒扫，提示清晰；不进入作业 |
| 9 | LAN 断开时完成一件 | 不卡死；本地 `work` / SQLite 有档；可开下一 SN |
| 10 | 换型下发后抽检一钉 | `#303` / 工艺与界面一致 |

## 签字

| 工位 | 日期 | 结果 | 备注 |
|------|------|------|------|
|  |  |  |  |

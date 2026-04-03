# LiteTelemetryMonitor

Windows app nhe de theo doi CPU/GPU utility, nhiet do, cong suat va FPS trong game.

## Muc tieu

- Nhe, cap nhat 1 giay/lan.
- Tuong thich cao:
  - CPU/GPU telemetry: su dung LibreHardwareMonitor.
  - FPS trong game: su dung PresentMon (tuy chon, co the bat/tat).
- Mini overlay luon noi tren desktop, khong inject vao game.

## Yeu cau

- Windows 10/11
- .NET 8 SDK (de build)
- PresentMon executable (neu muon theo doi FPS)

## Chay nhanh

1. Cai .NET 8 SDK.
2. Mo terminal tai thu muc `LiteTelemetryMonitor`.
3. Build va chay:

```powershell
dotnet restore
dotnet run
```

## Su dung FPS

1. Nhap ten process game, vi du `cs2.exe`.
2. Bam `Start FPS`.
3. App se tu dong tim PresentMon trong may, neu chua co thi tu dong tai ve `tools/PresentMon.exe`.
4. Nut `Browse (optional)` chi dung khi ban muon tu chon file `.exe` khac.

## Chon GPU theo doi

1. Tai muc `Tracked GPU`, chon GPU ban muon theo doi (ho tro laptop co iGPU + dGPU).
2. Bam `Refresh GPUs` neu vua mo game nang de cap nhat trang thai active/idle.
3. Overlay va bang telemetry se hien theo GPU duoc chon.

Neu gap loi quyen ETW (access denied), them user vao nhom `Performance Log Users` roi dang xuat/dang nhap lai.

## Su dung Mini Overlay

1. Overlay tu dong hien khi app khoi dong.
2. Dung nut `Show Overlay` / `Hide Overlay` tren form chinh de bat/tat nhanh.
3. Keo tha overlay bang chuot trai de doi vi tri.
4. Overlay la cua so desktop TopMost, khong can inject vao process game.

## Ghi chu thiet ke

- App su dung desktop overlay TopMost, khong inject vao process game de giu nhe va de tuong thich.
- FPS monitor la thanh phan tuy chon; tat di neu ban chi can CPU/GPU stats.

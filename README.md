# LiteTelemetryMonitor

Windows app nhe de theo doi CPU/GPU utility, nhiet do, cong suat va FPS trong game.

## Tinh nang chinh

- Giao dien modern (card-based), cap nhat realtime moi 1 giay.
- CPU/GPU telemetry bang LibreHardwareMonitor.
- FPS auto mode bang PresentMon:
  - Tu dong tai PresentMon neu may chua co.
  - Tu dong detect game foreground.
  - Tu dong start theo PID (khong can bam Start FPS).
- Mini overlay always-on-top, khong inject vao game process.
- Tuy chinh ten linh kien hien tren overlay bang click truc tiep trong MainForm.
- Luu ten custom CPU/GPU, tat app mo lai van giu nguyen.

## Yeu cau

- Windows 10/11
- .NET 8 SDK (de build)
- Quyen Administrator (khuyen nghi bat buoc cho PresentMon/ETW)
- Internet cho lan chay dau tien (de tai PresentMon)

## Chay nhanh

1. Cai .NET 8 SDK.
2. Mo terminal tai thu muc `LiteTelemetryMonitor`.
3. Build va chay:

```powershell
dotnet restore
dotnet run
```

## FPS Auto Mode

1. Mo app (nen chay voi quyen Admin).
2. App tu dong bootstrap PresentMon.
3. Khi ban focus vao game, app tu dong detect process foreground va auto start FPS monitor.
4. FPS status se hien trang thai:
- `FPS: running`
- `FPS: waiting for frame data (...)`
- `FPS: <warning/error>`

Khong can nhap process va khong can bam nut Start FPS.

## Tuy chinh ten hien thi tren Overlay

1. Tai panel `Realtime Telemetry`, click vao dong `CPU usage` hoac `GPU usage`.
2. Nhap ten ban muon hien thi tren overlay.
3. Bam `Save`.
4. Muon quay lai ten tu dong: mo lai popup, xoa het noi dung, bam `Save`.

Ten custom duoc luu vao:
- `%LOCALAPPDATA%\LiteTelemetryMonitor\preferences.json`

## Chon GPU theo doi

1. Tai muc `Tracked GPU`, chon GPU ban muon theo doi (ho tro laptop co iGPU + dGPU).
2. Bam `Refresh GPUs` neu vua mo game nang de cap nhat trang thai active/idle.
3. Overlay va bang telemetry se hien theo GPU duoc chon.

## Su dung Mini Overlay

1. Overlay tu dong hien khi app khoi dong.
2. Dung nut `Show Overlay` / `Hide Overlay` tren form chinh de bat/tat nhanh.
3. Keo tha overlay bang chuot trai de doi vi tri.
4. Overlay la cua so desktop TopMost, khong inject vao process game.
5. Neu da dat ten custom CPU/GPU, overlay se hien ten custom do.

## Build nhanh

```powershell
dotnet build
```

Hoac dung script:

```powershell
.\build.bat
```

## Troubleshooting

- FPS khong len / N/A:
  - Chac chan app dang chay voi quyen Administrator.
  - Vao game va giu game foreground vai giay.
  - Kiem tra dong FPS status de xem warning/error chi tiet.

- Loi ETW access denied:
  - Chay app bang Admin.
  - Hoac them user vao nhom `Performance Log Users`, sau do dang xuat/dang nhap lai.

- Khong tai duoc PresentMon:
  - Kiem tra internet/firewall/proxy.
  - Chay lai app de bootstrap lai.

## Ghi chu thiet ke

- App uu tien tuong thich va do on dinh: overlay desktop, khong inject.
- FPS monitor dung PresentMon + foreground PID detection de giam sai lech khi co nhieu process cung ten.

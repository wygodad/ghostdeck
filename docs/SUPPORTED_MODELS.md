# Supported models

> Auto-generated from [`Devices.cs`](../Core/Devices.cs) - the single source of truth. Do not edit by hand: regenerate with `GhostDeck.exe --dump-supported-md docs/SUPPORTED_MODELS.md` (CI fails when this file drifts from the code).

**170 laptop models** are recognised: **73 tested** on real hardware (MSI Alpha 17 C7VF / C7VG; MSI Bravo 15 B5DD; MSI Bravo 15 B7ED; MSI Bravo 15 C7V, Katana A15 AI B8VG; MSI Bravo 17 C7VE / D7VF / D7VFK; MSI Creator 16 AI Studio A1VHG; MSI Creator M14 A13VE; MSI Creator M16 B13VF, Pulse 15 B13VGK, Katana 15 B13UDXK / B13VFK / B13VGK, Crosshair 16 A13V; MSI Crosshair 15 B12UEZ / B12UGSZ; MSI Crosshair 16 HX AI D2XW; MSI Crosshair 16 HX E14WGK; MSI Crosshair 17 HX AI D2XW; MSI Crosshair 18 HX AI A2XW; MSI Crosshair A16 HX (D7W/D8W); MSI Crosshair A16 HX E8WGXK; MSI Cyborg 15 A12VF / A13VF / A13VE; MSI Cyborg 15 AI A1VFK / A1VEK; MSI Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG; MSI Cyborg 15 C13WEO / C2WF; MSI Cyborg A15 AI B2HWGKG / B2HWEKG; MSI GE66 Raider, GP66 Leopard; MSI GE76 Raider 11U / 11UH, GP76 Leopard 11UG; MSI GF63 Thin 11UC / 11SC; MSI GF63 Thin 9SC; MSI GF65 Thin 10UE; MSI GS66 Stealth; MSI GS66 Stealth 10UE / 10UH; MSI Katana 15 HX B14WEK / B14WFK / B14WGK; MSI Katana 17 B12UCXK / B12VGK / B12VEK; MSI Katana 17 HX B14WGK / B14WFK; MSI Katana GF66 11UE / 11UG; MSI Katana GF66 12U, Sword 15 A12UC; MSI Modern 14 C12M; MSI Prestige 14 AI Studio C1UDXG; MSI Prestige 16 AI Studio B1VFG / B1VGG; MSI Prestige 16 Studio A13VE, Summit E16 Flip A13VFT; MSI Prestige A16 AI+ A3HMG, Summit A16 AI+ A3HMTG; MSI Pulse 16 AI C1VGKG/C1VFKG; MSI Pulse 17 AI C1VGKG / C1VFKG; MSI Pulse A16 AI+ C3HWFKG; MSI Pulse/Katana 17 B13V/GK; MSI Raider 16 Max HX B2WJ, Raider 16 HX B2WI; MSI Raider A16 HX B8WH; MSI Raider A18 HX A7VIG; MSI Raider GE67 HX 12U; MSI Raider GE68 HX 14VGG; MSI Raider GE68 HX 14VIG, Vector 16 HX A13V; MSI Raider GE68HX 13V; MSI Raider GE76 12UE / 12UGS; MSI Raider GE78 HX 14VHG, Vector 17 HX A14VHG; MSI Raider GE78 HX Smart Touchpad 13V; MSI Raider GE78HX 13V, Vector 17 HX A14V; MSI Stealth 14 Studio A13VF / A13VE; MSI Stealth 16 AI+ B3WI / B3WH; MSI Stealth 16 Studio A13VG; MSI Stealth 18 HX AI A2XW; MSI Stealth A16 AI+ A3XWHG / A3XWIG; MSI Stealth A18 AI+ A3XWHG / A3XWJG; MSI Summit E14 Flip Evo A12MT, Prestige 14 H B13U; MSI Sword 16 HX B13V / B14V; MSI Sword 17 HX B14VGKG; MSI Thin 15 B12UCX / B12VE; MSI Thin GF63 12VE / 12VF / 12UCX; MSI Titan 18 HX A14V, Raider 18 HX A14V; MSI Titan 18 HX Dragon Edition, Titan 18 HX AI A2XWJG; MSI Vector 16 HX AI A2XWGG; MSI Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG; MSI Vector 17 HX AI A2XWHG; MSI Vector A16 HX A8WIG / A8WHG; MSI Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG; MSI Vector GP68 HX 13V; MSI Vector GP77 13VG; MSI Venture 16 AI A2HMG) and **97 experimental** (opt-in), built from the [msi-ec](https://github.com/BeardOverflow/msi-ec) register maps, with fan and temperature registers cross-checked against [MControlCenter](https://github.com/dmitry-s93/MControlCenter). Keyboard-backlight control covers models where msi-ec documents the EC brightness register; laptops with **per-key RGB keyboards** (SteelSeries) do not expose it and keep using their own Fn key (see [LIGHTING.md](LIGHTING.md) for the hardware research behind that). On an **unrecognised firmware the app stays read-only** (Status works, no writes), so it never touches wrong registers.

Column meaning:

- **Family** - EC register layout, not an MSI designation. **G2** = shift `0xD2` / fan `0xD4` / super-batt `0xEB` / charge `0xD7` (same as the tested board). **G1** = shift `0xF2` / fan `0xF4` / charge `0xEF`, older boards. The **G1** / **G2** names follow [msi-ec](https://github.com/BeardOverflow/msi-ec)'s own grouping so the two tables can be read side by side; GhostDeck derives the label from the shift address it already stores for each model.
- **Status** - &#9989; tested = verified on hardware; &#9887;&#65039; experimental = documented registers, not yet confirmed by an owner (the low-power "Silent" behaviour in particular).
- **Fan curve** - &#9989; editable = the curve tab writes the curve; &#9989; verified (opt-in) = the curve itself is owner-verified while the model still awaits its profile checks, so editing needs the Experimental opt-in; "(single fan)" = the laptop has one fan, the editor shows one curve and writes the CPU table (see [TWO-FAN-TABLES.md](TWO-FAN-TABLES.md)); &#9673; unverified = editable once Experimental is enabled, but the table addresses (CPU `0x6A`/`0x72`, GPU `0x82`/`0x8A`, shared across the G2 family by MControlCenter) are not yet confirmed on that exact model - compare with MSI Center first; &mdash; = no curve support (profiles only).
- **Super Battery** - whether the model exposes a super-battery throttle register.
- **RPM** - whether the fan-tachometer registers are known (so real fan RPM is shown), with their addresses. Verified only where hardware/dumps confirmed them.

Own an experimental model and can confirm it works (or doesn't)? Use the in-app **Report my model...** wizard (tray menu / Status window) or open a [Model support request](../../../issues/new?template=model-support.yml). The **Power test** sub-tab beside it measures the profiles instead of asking you to judge them by ear, and needs no MSI Center; see [TECHNICAL.md](TECHNICAL.md) §60.

| Model | EC firmware | Family | Status | Fan curve | Super Battery | RPM |
|---|---|---|---|---|---|---|
| MSI Alpha 17 C7VF / C7VG | `17KKIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Bravo 15 B5DD | `158KEMS1` | G1 | &#9989; tested | &#9989; editable | &mdash; | &mdash; |
| MSI Bravo 15 B7ED | `158PIMS1` | G2 | &#9989; tested | &#9673; unverified | &mdash; | &mdash; |
| MSI Bravo 15 C7V, Katana A15 AI B8VG | `158NIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Bravo 17 C7VE / D7VF / D7VFK | `17LNIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Creator 16 AI Studio A1VHG | `15F3EMS3` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Creator M14 A13VE | `14P1IWS1` | G2 | &#9989; tested | &#9673; unverified (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Creator M16 B13VF, Pulse 15 B13VGK, Katana 15 B13UDXK / B13VFK / B13VGK, Crosshair 16 A13V | `1585EMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair 15 B12UEZ / B12UGSZ | `1583EMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair 16 HX AI D2XW | `15P4EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &mdash; |
| MSI Crosshair 16 HX E14WGK | `2653EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair 17 HX AI D2XW | `17T4EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair 18 HX AI A2XW | `1841EMS1` | G2 | &#9989; tested | &#9673; unverified | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair A16 HX (D7W/D8W) | `15PLIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Crosshair A16 HX E8WGXK | `265LIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Cyborg 15 A12VF / A13VF / A13VE | `15K1IMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Cyborg 15 AI A1VFK / A1VEK | `15K2EMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG | `15Q3EMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Cyborg 15 C13WEO / C2WF | `15T1EMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Cyborg A15 AI B2HWGKG / B2HWEKG | `15QLIMS1` | G2 | &#9989; tested | &#9673; unverified (single fan) | &mdash; | &mdash; |
| MSI GE66 Raider, GP66 Leopard | `1543EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI GE76 Raider 11U / 11UH, GP76 Leopard 11UG | `17K3EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI GF63 Thin 11UC / 11SC | `16R6EMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI GF63 Thin 9SC | `16R3EMS1` | G1 | &#9989; tested | &#9989; editable (single fan) | &mdash; | &mdash; |
| MSI GF65 Thin 10UE | `16W2EMS1` | G1 | &#9989; tested | &#9989; editable | &mdash; | &mdash; |
| MSI GS66 Stealth | `16V1EMS1` | G1 | &#9989; tested | &mdash; | &mdash; | &mdash; |
| MSI GS66 Stealth 10UE / 10UH | `16V3EMS1` | G1 | &#9989; tested | &#9989; editable | &mdash; | &mdash; |
| MSI Katana 15 HX B14WEK / B14WFK / B14WGK | `1587EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Katana 17 B12UCXK / B12VGK / B12VEK | `17L5EMS2` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Katana 17 HX B14WGK / B14WFK | `17L7EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &mdash; |
| MSI Katana GF66 11UE / 11UG | `1581EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Katana GF66 12U, Sword 15 A12UC | `1584EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Modern 14 C12M | `14J1IMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Prestige 14 AI Studio C1UDXG | `14N2EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Prestige 16 AI Studio B1VFG / B1VGG | `15A2EMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Prestige 16 Studio A13VE, Summit E16 Flip A13VFT | `1594EMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Prestige A16 AI+ A3HMG, Summit A16 AI+ A3HMTG | `159KIMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Pulse 16 AI C1VGKG/C1VFKG | `15P3EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Pulse 17 AI C1VGKG / C1VFKG | `17T3EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Pulse A16 AI+ C3HWFKG | `15PKIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Pulse/Katana 17 B13V/GK | `17L5EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider 16 Max HX B2WJ, Raider 16 HX B2WI | `2651EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider A16 HX B8WH | `265KIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider A18 HX A7VIG | `182KIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE67 HX 12U | `1545IMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE68 HX 14VGG | `15M2IMS2` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE68 HX 14VIG, Vector 16 HX A13V | `15M1IMS2` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE68HX 13V | `15M2IMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE76 12UE / 12UGS | `17K4EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE78 HX 14VHG, Vector 17 HX A14VHG | `17S1IMS2` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE78 HX Smart Touchpad 13V | `17S2IMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Raider GE78HX 13V, Vector 17 HX A14V | `17S1IMS1`, `17S2IMS2` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Stealth 14 Studio A13VF / A13VE | `14K1EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Stealth 16 AI+ B3WI / B3WH | `2631EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Stealth 16 Studio A13VG | `15F2EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &mdash; |
| MSI Stealth 18 HX AI A2XW | `1833EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Stealth A16 AI+ A3XWHG / A3XWIG | `15FLIMS1` | G2 | &#9989; tested | &#9673; unverified | &mdash; | &mdash; |
| MSI Stealth A18 AI+ A3XWHG / A3XWJG | `183KIMS1` | G2 | &#9989; tested | &#9673; unverified | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Summit E14 Flip Evo A12MT, Prestige 14 H B13U | `14F1EMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Sword 16 HX B13V / B14V | `15P2EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Sword 17 HX B14VGKG | `17T2EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &mdash; |
| MSI Thin 15 B12UCX / B12VE | `16R8IMS2` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Thin GF63 12VE / 12VF / 12UCX | `16R8IMS1` | G2 | &#9989; tested | &#9989; editable (single fan) | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Titan 18 HX A14V, Raider 18 HX A14V | `1822EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Titan 18 HX Dragon Edition, Titan 18 HX AI A2XWJG | `1824EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector 16 HX AI A2XWGG | `15M4EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG | `15M3EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector 17 HX AI A2XWHG | `17S3EMS1` | G2 | &#9989; tested | &#9673; unverified | &#10003; | &mdash; |
| MSI Vector A16 HX A8WIG / A8WHG | `15MMIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG | `182LIMS1` | G2 | &#9989; tested | &#9989; editable | &mdash; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector GP68 HX 13V | `15M1IMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Vector GP77 13VG | `17K7EMS1` | G2 | &#9989; tested | &#9989; editable | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Venture 16 AI A2HMG | `2612EMS1` | G2 | &#9989; tested | &#9673; unverified (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| Monster Tulpar T7 V25.1 (MSI MS-17K3 board) | `17K3EF81` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Creator 15 A11UE | `16V4EMS2` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Creator 17 B11UE | `17M1EMS2` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Creator Z16 A11UE | `1571EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Creator Z16 A12U | `1572EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Creator Z17 A12UGST | `17N1EMS1` | G2 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &#10003; | &mdash; |
| MSI CreatorPro Z16HXStudio B13VJTO / B13VKTO | `15G2EWS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Crosshair 17 B12UGZ, Katana GF76 12UE | `17L3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Cyborg 14 A13VF | `14P1IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI GS66 Stealth 11UE / 11UG | `16V4EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Katana 15 B12VEK / B12VFK / B12VGK / B12UDXK | `1585EMS2` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Katana GF66 | `1582EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Katana GF66 12UDO | `1584IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Katana GF76 | `17L1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Katana GF76 11UC / 11UD | `17L2EMS1` | G2 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Katana GF76 12UC | `17L4EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Modern 14 B11M | `14D2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Modern 14 B11MOU | `14D3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Modern 14 H D13M | `14L1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Modern 15 A11M | `1552EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Modern 15 B11M | `15H3IMS1` | G2 | &#9887;&#65039; experimental | &#9989; verified (opt-in) (single fan) | &#10003; | &#10003; 0xC8:C9 (16-bit) |
| MSI Modern 15 B12HW | `15H2IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Modern 15 B13M | `15H1IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Modern 15 H AI C1MG | `15H5EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Modern 15 H B13M | `15H4IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Prestige 13 AI Evo A1MG | `13Q2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 13 AI+ Evo A2VMG | `13Q3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 14 A11SCX | `14C4EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 14 AI Evo C1MG | `14N1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Prestige 14 Evo A12M | `14C6EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 14 Flip AI+ D3MTG | `14T2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Prestige 15 A11SCX | `16S6EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Prestige 15 A12SC / A12UC | `16S8EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Prestige 16 AI Evo B1MG | `15A1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 16 AI+ Evo B2VMG | `15A3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Prestige 16 AI+ MercedesAMG B2VMG | `15A3EBA1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Raider GE77 HX 12UGS, Vector GP76HX 12UHS | `17K5IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Stealth 14 AI Studio A1VGG / A1VFG | `14K2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 15 A13V | `16V6EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 15M A11SEK | `1562EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 15M A11UEK | `1563EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 15M B12UE | `15B1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 16 AI A2HWFG | `15F5EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 16 AI Studio A1VFG | `15F4EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 16 AI Studio A1VHG | `15F3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth 17 Studio A13VI | `17P2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth A16 AI+ A3XVFG / A3XVGG | `15FKIMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth A16 Mercedes AMG AI+ A3XWGG | `15FMIBA1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth GS66 12UE / 12UGS | `16V5EMS1` | G2 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &#10003; | &mdash; |
| MSI Stealth GS76 11UG | `17M1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Stealth GS77 12U | `17P1EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Summit 13 AI+ Evo A2VM | `13P5EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Summit E13 Flip A12MT | `13P3EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Summit E16 AI Studio A1VETG | `1596EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Summit E16 Flip A11UCT | `1591EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Summit E16 Flip A12UCT / A12MT | `1592EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Thin A15 B7VF | `16RKIMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Thin A15 B7VF | `16RKIMS2` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Thin GF63 12HW | `16R7IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified (single fan) | &#10003; | &mdash; |
| MSI Titan GT77 12UHS | `17Q1IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Titan GT77HX 13VH | `17Q2IMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Vector GP66 12UGS, Raider GE66 12UGS | `1544EMS1` | G2 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &#10003; | &#10003; 0xC8:C9/0xCA:CB (16-bit) |
| MSI Venture 14 AI A2HMG | `14Q2EMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Venture A14 AI+ A3HMG | `14QKIMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Venture A15 AI A2HMG / A2HMTG | `15QKIMS1` | G2 | &#9887;&#65039; experimental | &#9673; unverified | &#10003; | &mdash; |
| MSI Alpha 15 A3DDK | `16U6EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Alpha 15 B5EE / B5EEK | `158LEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Alpha 17 B5EEK | `17LLEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Bravo 15 A4DDR | `16WKEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Bravo 15 B5ED | `158MEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Bravo 17 A4DDR / A4DDK | `17FKEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Creator 15 A10SD | `16V2EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &#10003; | &mdash; |
| MSI Delta 15 A5EFK | `15CKEMS1` | G1 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &mdash; | &mdash; |
| MSI GE66 Raider 10SF | `1541EMS1` | G1 | &#9887;&#65039; experimental | &#9989; verified (opt-in) | &mdash; | &mdash; |
| MSI GE76 Raider 10UE / 10UG | `17K2EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF63 8RC-249 | `16R1EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF63 Thin 10SCX / 10SCS | `16R4EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF63 Thin 10U / 10SC / 10UC | `16R5EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF63 Thin 9SCSR | `16R4EMS2` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF65 Thin 10SCSXR / 10SD / 10SDR / 10SE / 10SER | `16W1EMS2` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GF65 Thin 9SE / 9SD | `16W1EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GL65 / GP65 Leopard 10S, GL65 Leopard 9SD | `16U7EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GP66 Leopard 10UG / 10UE / 10UH | `1542EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GS65 Stealth | `16Q4EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GS65 Stealth Thin 8RE / 8RF | `16Q2EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI GV62 8RD | `16JFEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 14 B10MW | `14D1EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 14 B4MW | `14DKEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 14 B5M | `14DLEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 14 C5M | `14JKEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 15 A10M | `1551EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 15 A5M | `155LEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Modern 15 B7M | `15HKEMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI P65 Creator 8RE | `16Q3EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Prestige 14 A10SC | `14C1EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI Prestige 15 A10SC | `16S3EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |
| MSI PS63 MODERN 8RD | `16S1EMS1` | G1 | &#9887;&#65039; experimental | &mdash; | &mdash; | &mdash; |


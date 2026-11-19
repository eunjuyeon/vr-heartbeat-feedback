# VR-Realismus & Meta Quest 3S Performance-Leitfaden

Dieses Dokument bewertet realistische Umgebungs-Optionen für die **Meta Quest 3S (Standalone, Snapdragon XR2 Gen 2)** und erklärt, wie die Balance aus **hoher Immersion** und **stabilem 72–90 Hz Stereo-Rendering** gewahrt bleibt.

---

## 1. Warum Performance in einer Herzfrequenz-Studie methodisch kritisch ist

- **Cybersickness verfälscht Herzrate & HRV:** Frame-Drops unter `72 Hz` oder asynchrone Reprojection erzeugen sofort Unwohlsein (höhere FMS-Werte) und erhöhen die sympathische Aktivierung ($\text{HR}\uparrow$, $\text{RMSSD}\downarrow$) — das würde den manipulierten Biofeedback-Effekt direkt überlagern.
- **Standalone-Limit der Quest 3S:** Die mobile GPU rendert Stereo-Bilder mit hoher Pixelzahl. Schwere PCVR-Waldpakete (unoptimierte PBR-Texturen, dichte Alpha-Blätter mit 10+ Overdraw-Schichten, Echtzeit-Schatten auf Gras/Bäumen) brechen auf Standalone-Brillen ohne aggressive Optimierung ein.

---

## 2. Bereits umgesetzte Realismus-Upgrades (Built-in RP, Quest-3S-optimiert)

In dieser Branch wurde [`ForestClearingBuilder.cs`](../VR%20Template/Assets/Editor/ForestClearingBuilder.cs) gezielt aufgewertet, ohne externe Asset-Store-Abhängigkeiten oder schwere Frame-Drops zu erzeugen:

1. **Normal Maps auf Boden, Rinde, Holz & Felsen:**
   - Prozedural erzeugte Tangent-Space Normal Maps (`MeadowDetail_Normal.png`, `BirchBark_Normal.png`, `PineBark_Normal.png`, `MossyRock_Normal.png`) plus Dual-Frequency Tiling im [`VRStudy_VertexColorGround.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_VertexColorGround.shader) verhindern flache „Plastik-Flächen“ und sichtbare Kachel-Muster.
2. **Botanische Alpha-Cutout-Baumkronen statt geometrischer Kugeln/Kegel:**
   - Eigens generierte hochauflösende Ast-/Blatt-Texturen (`BirchLeafSprig.png`, `OakLeafSprig.png`, `PineNeedleBough.png`) mit `mipMapsPreserveCoverage = true` (Blätter verschwinden auf Distanz nicht) und vorkompensierter grüner Hintergrundfarbe gegen dunkle Alpha-Ränder.
   - Gerendert über [`VRStudy_RealisticFoliageCutout.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_RealisticFoliageCutout.shader) (`GPU Instancing` + `addshadow` für echten gefleckten Blattschatten auf der Wiese + sphärische Volumen-Normalen für weiche 3D-Lichtmodellierung).
   - **Dreieck-Budget:** Nur ca. `120–192` Dreiecke pro Baumkrone (sparsamer als hochunterteilte Kugeln!).
3. **Organische Kumuluswolken & verfeinerte First-Person-Hände:**
   - Mehr-lappige Wolkencluster (`CloudPuffCluster.png`) statt runder Partikelpunkte; nahtlose Handgelenk-/Unterarmübergänge ohne offene Kanten beim Blick nach unten.

---

## 3. Optionen für noch höheren Fotorealismus (externe Packages & Einschätzung)

Falls ein noch fotorealistischerer Look gewünscht ist, gibt es drei praxiserprobte Wege — hier mit klarer Quest-3S-Bewertung:

### Option A (Bestes Verhältnis aus Realismus & Quest-3S-FPS): 360°-Wald-HDRI + 3D-Nahbereich
Da die Teilnehmenden **stationär** sitzen oder stehen (keine Fortbewegung), reicht ein realistischer 3D-Nahbereich (`0–18 m`) kombiniert mit einer fotorealistischen **360°-Panorama-Skybox** für den fernen Wald:
1. Lade eine lizenzfreie 360°-Waldlichtungs-HDRI/EXR (CC0) bei **Poly Haven** (z. B. *Forest Slope*, *Sunflowers / Meadow Clearing*, 4K reicht für Quest 3S).
2. Importiere die Datei als Cube/Latitude-Longitude Panorama (`Skybox/Panoramic`-Material).
3. Weise das Material im `ForestSkyboxMat` zu (oder als `RenderSettings.skybox`) und entferne den äußeren Hintergrund-Baumring (`r > 40 m`).
4. **Vorteil:** Sofortiger Fotorealismus am Horizont bei **geringerer** GPU-Last als hunderte ferne 3D-Bäume!

### Option B: Kostenlose Unity Asset Store Nature-Packs
- **Gute leichte Ausgangspunkte:**
  - *Environment Pack: Free Forest Sample* (Supercyan)
  - *Nature Starter Kit 2* (Shapes)
  - *Conifers [BOTD]* (Unity Technologies — **nur** mit stark reduziertem LOD1/LOD2 und gebackener Beleuchtung!)
- **Vorsicht bei „vorgerenderten“/AAA-Waldpaketen (z. B. Quixel Megascans / Book of the Dead Vollversion):**
  - Out-of-the-box für **PCVR** gebaut (4K-Texturen, komplexe Shader, hohe Overdraw-Büsche). Für die Quest 3S müssen zwingend:
    - Maximal 1–2 LOD-Stufen mit `< 1500` Tris pro nahem Baum genutzt werden,
    - Echtzeit-Schatten auf Blättern/Gras deaktiviert und durch **Baked Lightmaps** ersetzt werden,
    - Texturen auf **ASTC 4×4 / 6×6** komprimiert werden.

---

## 4. Checkliste vor dem Quest-3S-APK-Build

Der aktuell installierte Unity-Editor (`6000.3.28f1`) besitzt derzeit nur `MacStandaloneSupport`. Für den produktiven Quest-3S-Build:
1. **Unity Hub:** Modul **Android Build Support** (inkl. SDK/NDK/OpenJDK) nachinstallieren.
2. **Packages:** `com.unity.xr.management` + `com.unity.xr.openxr` (oder Meta XR SDK) installieren; im **Build Target Android** **OpenXR** + **Meta Quest** Feature Group aktivieren.
3. **Empfohlene Quest-3S-Settings:**
   - **Fixed Foveated Rendering (FFR):** `Medium` oder `High`
   - **Target Frame Rate:** `72 Hz` oder `90 Hz` konstant
   - **Color Space:** Optional Umstellung auf **Linear** + erneute kurze Helligkeitskontrolle (oder **Gamma** beibehalten, wie aktuell feinabgestimmt)
   - **Texture Compression:** `ASTC` (Global oder `ASTC 6x6` auf Umgebungs-Texturen)
   - **Static Batching & GPU Instancing:** Beides aktiv lassen (`ForestEnvironment` ist bereits konsequent statisch/instanziert aufgebaut).

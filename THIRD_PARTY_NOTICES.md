# Third-Party Notices

This application incorporates assets, libraries, and animation data derived from the following open-source projects:

## Magic UI — Particles

- Project: https://magicui.design/docs/components/particles
- Source: https://github.com/magicuidesign/magicui/blob/main/apps/www/registry/magicui/particles.tsx
- Usage: `Desktop/Assets/StardustAtlas.png` is generated directly by rendering the unmodified Magic UI `Particles` component (multi-depth transparent layers cropped outside the 20px edge-fade zone and composed into a 72-frame 2× HiDPI seamless loop atlas).
- License: MIT License (Copyright (c) Magic UI)

## Motion — Spring Generator

- Project: https://motion.dev/docs/spring
- Source: https://github.com/motiondivision/motion (`motion@15.0.3`)
- Usage: `MotionSpringEasing` in `Desktop/Effort.cs` uses the 400ms piecewise-linear spring curve sampled directly from Motion's official `spring(0.19, 0.14)` generator.
- License: MIT License (Copyright (c) 2024 Motion B.V.)

## Svg.Skia

- Project: https://github.com/wieslawsoltes/Svg.Skia (`Svg.Skia@2.0.0.4`)
- Usage: Renders AI-generated SVG vector diagrams onto SkiaSharp canvases in `Desktop/Widgets/SvgWidget.cs`.
- License: MIT License (Copyright (c) Wiesław Šoltés)

## ScottPlot / ScottPlot.Avalonia

- Project: https://github.com/ScottPlot/ScottPlot (`ScottPlot.Avalonia@5.0.56`)
- Usage: Renders interactive, zoomable/pannable mathematical function plots, shaded definite integrals, and tangent lines in `Desktop/Widgets/PlotWidget.cs`.
- License: MIT License (Copyright (c) Scott Harden)

## AngouriMath

- Project: https://github.com/asc-community/AngouriMath (`AngouriMath@2.11.8`)
- Usage: Powers deterministic symbolic algebra, differentiation, integration, limits, equation solving, and algebraic equality verification in `AI/MathVerifier.cs`.
- License: MIT License (Copyright (c) AngouriMath Contributors)

## PdfPig

- Project: https://github.com/UglyToad/PdfPig (`PdfPig@0.1.16`)
- Usage: Extracts per-page text from uploaded PDF study materials and exam papers in `AI/DocumentReader.cs`.
- License: Apache License 2.0 (Copyright (c) UglyToad)

## DocumentFormat.OpenXml

- Project: https://github.com/dotnet/Open-XML-SDK (`DocumentFormat.OpenXml@3.5.1`)
- Usage: Extracts structured text from uploaded Word (`.docx`), PowerPoint (`.pptx`), and Excel (`.xlsx`) files in `AI/DocumentReader.cs`.
- License: MIT License (Copyright (c) Microsoft Corporation)

## SmartReader

- Project: https://github.com/StrumentiResistenti/SmartReader (`SmartReader@0.13.0`)
- Usage: Provides Mozilla Readability-based web article main-content extraction for local web search and deep page reading in `AI/LocalWebSearch.cs`.
- License: Apache License 2.0 (Copyright (c) Gabriele Tomassetti / StrumentiResistenti, derived from Mozilla Readability)

## ModelContextProtocol C# SDK

- Project: https://github.com/modelcontextprotocol/csharp-sdk (`ModelContextProtocol@2.5.0`)
- Usage: Connects external stdio and HTTP Model Context Protocol (MCP) tool servers into Taiye's Agentic Tool Loop in `AI/McpHost.cs`.
- License: MIT License (Copyright (c) Model Context Protocol Contributors)

---

MIT-licensed projects listed above are distributed under the MIT License (and Apache-2.0 projects under the Apache License, Version 2.0):

```text
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

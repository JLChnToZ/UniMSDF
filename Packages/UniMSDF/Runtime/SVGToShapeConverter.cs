using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using UnityEngine;
using UnityEngine.Pool;
using Unity.Mathematics;
using Unity.Collections;
using UniMSDF.MSDFGenCSharp;

using static Unity.Mathematics.math;

namespace UniMSDF {
    public static class SVGToShapeConverter {
        private const string SVGNamespace = "http://www.w3.org/2000/svg";
        // Kappa: cubic Bézier approximation constant for a quarter-circle arc
        private const float Kappa = 0.5522847498f;
        private static readonly Regex pathRegex = new Regex(@"([MZLHVCSQTA])|([-+]?\d*\.?\d+(?:E[-+]?\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex numberRegex = new Regex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:E[-+]?\d+)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex transformRegex = new Regex(@"(\w+)\s*\(([^)]*)\)", RegexOptions.Compiled);
        private static readonly Regex userUnitRegex = new Regex(@"[A-Z%]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Imports an SVG file and converts it to a Shape.</summary>
        public static Shape Convert(string svgContent, out float2 originalSize, Allocator allocator = Allocator.Temp) {
            var shape = new Shape(allocator, true);
            try {
                var xmlDoc = new XmlDocument();
                xmlDoc.LoadXml(svgContent);
                var svgNode = xmlDoc.DocumentElement;
                if (svgNode == null)
                    throw new XmlException("SVG document has no root element.");

                // 1. Determine dimensions and coordinate transform from viewBox / width / height
                originalSize = DetermineSize(svgNode);
                var viewTransform = ParseViewTransform(svgNode, ref originalSize);

                // 2. Parse all geometric elements recursively
                ParseChildren(svgNode, shape, viewTransform, allocator);

                shape.Normalize();
                shape.OrientContours();
                return shape;
            } catch {
                shape.Dispose();
                throw;
            }
        }

        private static float2 DetermineSize(XmlElement svgNode) {
            float w = ParseLength(GetAttr(svgNode, "width"), float.NaN);
            float h = ParseLength(GetAttr(svgNode, "height"), float.NaN);
            return float2(w, h);
        }

        // -----------------------------------------------------------------------
        // Viewport / coordinate transform
        // -----------------------------------------------------------------------

        /// <summary>
        /// Returns a float2x3 affine transform mapping SVG user units to shape coordinates.
        /// The first two columns are the linear transform; the third is the translation.
        /// </summary>
        private static float2x3 ParseViewTransform(XmlElement svgNode, ref float2 originalSize) {
            // identity by default
            float tx = 0, ty = 0, sx = 1, sy = 1;

            string viewBoxAttr = GetAttr(svgNode, "viewBox");
            if (!string.IsNullOrEmpty(viewBoxAttr)) {
                using var numsPool = ParseNumbersPooled(viewBoxAttr, out var nums);
                if (nums.Count == 4) {
                    float vbX = nums[0], vbY = nums[1], vbW = nums[2], vbH = nums[3];
                    if (float.IsNaN(originalSize.x) || originalSize.x <= 0f) originalSize.x = vbW;
                    if (float.IsNaN(originalSize.y) || originalSize.y <= 0f) originalSize.y = vbH;
                    if (vbW != 0 && vbH != 0) {
                        sx = originalSize.x / vbW;
                        sy = originalSize.y / vbH;
                    }
                    tx = -vbX * sx;
                    ty = -vbY * sy;
                }
            }

            // row-major: [ [sx, 0, tx], [0, sy, ty] ]
            return float2x3(sx, 0f, tx, 0f, sy, ty);
        }

        private static float ParseLength(string value, float fallback) {
            if (string.IsNullOrEmpty(value)) return fallback;
            // Strip unit suffixes (px, pt, mm, etc.) — treat all as user units
            value = userUnitRegex.Replace(value, "");
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        // -----------------------------------------------------------------------
        // Transform attribute parsing
        // -----------------------------------------------------------------------

        private static float2x3 ParseTransformAttr(string attr, float2x3 parent) {
            if (string.IsNullOrEmpty(attr)) return parent;
            var result = parent;
            // Match each transform function
            var matches = transformRegex.Matches(attr);
            foreach (Match m in matches) {
                string func = m.Groups[1].Value.ToLowerInvariant();
                using var argsPool = ParseNumbersPooled(m.Groups[2].Value, out var args);
                float2x3 local;
                switch (func) {
                    case "matrix" when args.Count == 6:
                        // SVG matrix(a b c d e f) → [a c e; b d f]
                        local = float2x3(args[0], args[2], args[4], args[1], args[3], args[5]);
                        result = ConcatTransforms(result, local);
                        break;
                    case "translate":
                        float ttx = args.Count > 0 ? args[0] : 0f;
                        float tty = args.Count > 1 ? args[1] : 0f;
                        local = float2x3(1f, 0f, ttx, 0f, 1f, tty);
                        result = ConcatTransforms(result, local);
                        break;
                    case "scale":
                        float ssx = args.Count > 0 ? args[0] : 1f;
                        float ssy = args.Count > 1 ? args[1] : ssx;
                        local = float2x3(ssx, 0f, 0f, 0f, ssy, 0f);
                        result = ConcatTransforms(result, local);
                        break;
                    case "rotate":
                        float angle = args.Count > 0 ? args[0] * PI / 180f : 0f;
                        float cx = args.Count > 1 ? args[1] : 0f;
                        float cy = args.Count > 2 ? args[2] : 0f;
                        sincos(angle, out float sinA, out float cosA);
                        // translate(-cx,-cy) then rotate then translate(cx,cy)
                        local = float2x3(
                            cosA, -sinA, cx - cosA * cx + sinA * cy,
                            sinA, cosA, cy - sinA * cx - cosA * cy);
                        result = ConcatTransforms(result, local);
                        break;
                }
            }
            return result;
        }

        /// <summary>Concatenates two affine transforms: applies <paramref name="b"/> before <paramref name="a"/>.</summary>
        private static float2x3 ConcatTransforms(float2x3 a, float2x3 b) {
            var result = mul(float2x2(a.c0, a.c1), b);
            result.c2 += a.c2;
            return result;
        }

        private static float2 ApplyTransform(float2x3 t, float2 p) =>
            mul(float2x2(t.c0, t.c1), p) + t.c2;

        // -----------------------------------------------------------------------
        // Recursive element traversal
        // -----------------------------------------------------------------------

        private static void ParseChildren(XmlNode parent, Shape shape, float2x3 transform, Allocator allocator) {
            foreach (XmlNode node in parent.ChildNodes) {
                if (node.NodeType != XmlNodeType.Element) continue;
                var el = (XmlElement)node;
                var localTransform = ParseTransformAttr(GetAttr(el, "transform"), transform);
                string tag = el.LocalName.ToLowerInvariant();
                switch (tag) {
                    case "g": ParseChildren(el, shape, localTransform, allocator); break;
                    case "path": ParsePath(GetAttr(el, "d"), shape, localTransform, allocator); break;
                    case "rect": ParseRect(el, shape, localTransform, allocator); break;
                    case "circle": ParseCircle(el, shape, localTransform, allocator); break;
                    case "ellipse": ParseEllipse(el, shape, localTransform, allocator); break;
                    case "line": ParseLine(el, shape, localTransform, allocator); break;
                    case "polyline": ParsePolyline(el, shape, localTransform, false, allocator); break;
                    case "polygon": ParsePolyline(el, shape, localTransform, true, allocator); break;
                    // <defs>, <use>, <symbol>, <text>, <image>, etc. are silently skipped
                }
            }
        }

        // -----------------------------------------------------------------------
        // Primitive shape parsers
        // -----------------------------------------------------------------------

        private static void ParseRect(XmlElement el, Shape shape, float2x3 t, Allocator allocator) {
            float x = ParseAttrFloat(el, "x", 0f);
            float y = ParseAttrFloat(el, "y", 0f);
            float w = ParseAttrFloat(el, "width", 0f);
            float h = ParseAttrFloat(el, "height", 0f);
            float rx = ParseAttrFloat(el, "rx", -1f);
            float ry = ParseAttrFloat(el, "ry", -1f);
            if (w <= 0 || h <= 0) return;
            // Resolve rx/ry
            if (rx < 0 && ry < 0) { rx = 0; ry = 0; }
            else if (rx < 0) rx = ry;
            else if (ry < 0) ry = rx;
            float2 radius = min(float2(rx, ry), 0.5f * float2(w, h));
            rx = radius.x;
            ry = radius.y;

            var contour = shape.AddContour(allocator);
            if (rx == 0 && ry == 0) {
                // Simple rectangle
                float2 p00 = ApplyTransform(t, float2(x, y));
                float2 p10 = ApplyTransform(t, float2(x + w, y));
                float2 p11 = ApplyTransform(t, float2(x + w, y + h));
                float2 p01 = ApplyTransform(t, float2(x, y + h));
                contour.Add(EdgeSegment.Create(p00, p10));
                contour.Add(EdgeSegment.Create(p10, p11));
                contour.Add(EdgeSegment.Create(p11, p01));
                contour.Add(EdgeSegment.Create(p01, p00));
            } else {
                // Rounded rectangle — straight edges + quarter-ellipse corners
                // Top edge (left to right, top side)
                float2 tl0 = ApplyTransform(t, float2(x + rx, y));
                float2 tl1 = ApplyTransform(t, float2(x + w - rx, y));
                // Top-right corner
                float2 tr0 = ApplyTransform(t, float2(x + w, y + ry));
                // Right edge
                float2 tr1 = ApplyTransform(t, float2(x + w, y + h - ry));
                // Bottom-right corner
                float2 br0 = ApplyTransform(t, float2(x + w - rx, y + h));
                // Bottom edge
                float2 br1 = ApplyTransform(t, float2(x + rx, y + h));
                // Bottom-left corner
                float2 bl0 = ApplyTransform(t, float2(x, y + h - ry));
                // Left edge
                float2 bl1 = ApplyTransform(t, float2(x, y + ry));

                // Control point offsets (kappa * radius)
                float kx = Kappa * rx, ky = Kappa * ry;

                contour.Add(EdgeSegment.Create(tl0, tl1));
                // Top-right arc
                contour.Add(EdgeSegment.Create(
                    tl1,
                    ApplyTransform(t, float2(x + w - rx + kx, y)),
                    ApplyTransform(t, float2(x + w, y + ry - ky)),
                    tr0
                ));
                contour.Add(EdgeSegment.Create(tr0, tr1));
                // Bottom-right arc
                contour.Add(EdgeSegment.Create(
                    tr1,
                    ApplyTransform(t, float2(x + w, y + h - ry + ky)),
                    ApplyTransform(t, float2(x + w - rx + kx, y + h)),
                    br0
                ));
                contour.Add(EdgeSegment.Create(br0, br1));
                // Bottom-left arc
                contour.Add(EdgeSegment.Create(
                    br1,
                    ApplyTransform(t, float2(x + rx - kx, y + h)),
                    ApplyTransform(t, float2(x, y + h - ry + ky)),
                    bl0
                ));
                contour.Add(EdgeSegment.Create(bl0, bl1));
                // Top-left arc
                contour.Add(EdgeSegment.Create(
                    bl1,
                    ApplyTransform(t, float2(x, y + ry - ky)),
                    ApplyTransform(t, float2(x + rx - kx, y)),
                    tl0
                ));
            }
        }

        private static void ParseCircle(XmlElement el, Shape shape, float2x3 t, Allocator allocator) {
            float cx = ParseAttrFloat(el, "cx", 0f);
            float cy = ParseAttrFloat(el, "cy", 0f);
            float r = ParseAttrFloat(el, "r", 0f);
            if (r <= 0) return;
            AddEllipseContour(shape, t, cx, cy, r, r, allocator);
        }

        private static void ParseEllipse(XmlElement el, Shape shape, float2x3 t, Allocator allocator) {
            float cx = ParseAttrFloat(el, "cx", 0f);
            float cy = ParseAttrFloat(el, "cy", 0f);
            float rx = ParseAttrFloat(el, "rx", 0f);
            float ry = ParseAttrFloat(el, "ry", 0f);
            if (rx <= 0 || ry <= 0) return;
            AddEllipseContour(shape, t, cx, cy, rx, ry, allocator);
        }

        private static void AddEllipseContour(Shape shape, float2x3 t, float cx, float cy, float rx, float ry, Allocator allocator) {
            float kx = Kappa * rx, ky = Kappa * ry;
            // 4 quarter-arc cubic Bézier segments going clockwise (SVG default)
            float2 top = ApplyTransform(t, float2(cx, cy - ry));
            float2 right = ApplyTransform(t, float2(cx + rx, cy));
            float2 bottom = ApplyTransform(t, float2(cx, cy + ry));
            float2 left = ApplyTransform(t, float2(cx - rx, cy));
            var contour = shape.AddContour(allocator);
            contour.Add(EdgeSegment.Create(top, ApplyTransform(t, float2(cx + kx, cy - ry)), ApplyTransform(t, float2(cx + rx, cy - ky)), right));
            contour.Add(EdgeSegment.Create(right, ApplyTransform(t, float2(cx + rx, cy + ky)), ApplyTransform(t, float2(cx + kx, cy + ry)), bottom));
            contour.Add(EdgeSegment.Create(bottom, ApplyTransform(t, float2(cx - kx, cy + ry)), ApplyTransform(t, float2(cx - rx, cy + ky)), left));
            contour.Add(EdgeSegment.Create(left, ApplyTransform(t, float2(cx - rx, cy - ky)), ApplyTransform(t, float2(cx - kx, cy - ry)), top));
        }

        private static void ParseLine(XmlElement el, Shape shape, float2x3 t, Allocator allocator) {
            float x1 = ParseAttrFloat(el, "x1", 0f);
            float y1 = ParseAttrFloat(el, "y1", 0f);
            float x2 = ParseAttrFloat(el, "x2", 0f);
            float y2 = ParseAttrFloat(el, "y2", 0f);
            var contour = shape.AddContour(allocator);
            contour.Add(EdgeSegment.Create(ApplyTransform(t, float2(x1, y1)), ApplyTransform(t, float2(x2, y2))));
        }

        private static void ParsePolyline(XmlElement el, Shape shape, float2x3 t, bool close, Allocator allocator) {
            using var pool = ParsePointListPooled(GetAttr(el, "points"), out var pts);
            if (pts.Count < 2) return;
            var contour = shape.AddContour(allocator);
            for (int i = 0; i < pts.Count - 1; i++)
                contour.Add(EdgeSegment.Create(ApplyTransform(t, pts[i]), ApplyTransform(t, pts[i + 1])));
            if (close && pts.Count > 2)
                contour.Add(EdgeSegment.Create(ApplyTransform(t, pts[^1]), ApplyTransform(t, pts[0])));
        }

        // -----------------------------------------------------------------------
        // Path data parser
        // -----------------------------------------------------------------------

        private static void ParsePath(string d, Shape shape, float2x3 t, Allocator allocator) {
            if (string.IsNullOrEmpty(d)) return;
            using var pool = TokenizePathPooled(d, out var tokens);
            int i = 0;
            float2 current = default;
            float2 startPoint = default;
            float2 lastControl = default;  // for S/s and T/t reflection
            char lastCmd;
            Contour contour = default;

            while (i < tokens.Count) {
                string token = tokens[i];
                if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) {
                    // It's a command character
                    char cmd = token[0];
                    i++;
                    bool rel = char.IsLower(cmd);
                    char cmdUpper = char.ToUpperInvariant(cmd);
                    lastCmd = cmdUpper;

                    // Read numeric args and process command(s) (implicit repetition)
                    do {
                        switch (cmdUpper) {
                            case 'M': {
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                // Close previous contour implicitly if needed
                                if (contour.edges.IsCreated && contour.edges.Length > 0)
                                    CloseContour(contour, current, startPoint, t);
                                contour = shape.AddContour(allocator);
                                current = startPoint = p;
                                lastControl = current;
                                // Subsequent coordinate pairs after M are treated as implicit L
                                cmdUpper = 'L';
                                rel = char.IsLower(cmd);
                                break;
                            }
                            case 'Z': {
                                if (contour.edges.IsCreated && contour.edges.Length > 0)
                                    CloseContour(contour, current, startPoint, t);
                                contour = default;
                                current = startPoint;
                                lastControl = current;
                                break;
                            }
                            case 'L': {
                                EnsureContour(shape, ref contour, allocator);
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, p)));
                                lastControl = p;
                                current = p;
                                break;
                            }
                            case 'H': {
                                EnsureContour(shape, ref contour, allocator);
                                float x = ReadNum(tokens, ref i);
                                float2 p = rel ?
                                    current + float2(x, 0f) :
                                    float2(x, current.y);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, p)));
                                lastControl = p;
                                current = p;
                                break;
                            }
                            case 'V': {
                                EnsureContour(shape, ref contour, allocator);
                                float y = ReadNum(tokens, ref i);
                                float2 p = rel ?
                                    current + float2(0f, y) :
                                    float2(current.x, y);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, p)));
                                lastControl = p;
                                current = p;
                                break;
                            }
                            case 'C': {
                                EnsureContour(shape, ref contour, allocator);
                                float2 c1 = ReadPoint(tokens, ref i, rel, current);
                                float2 c2 = ReadPoint(tokens, ref i, rel, current);
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, c1), ApplyTransform(t, c2), ApplyTransform(t, p)));
                                lastControl = c2;
                                current = p;
                                break;
                            }
                            case 'S': {
                                EnsureContour(shape, ref contour, allocator);
                                // Reflect c2 of previous cubic
                                float2 c1 = (lastCmd == 'C' || lastCmd == 'S') ? 2f * current - lastControl : current;
                                float2 c2 = ReadPoint(tokens, ref i, rel, current);
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, c1), ApplyTransform(t, c2), ApplyTransform(t, p)));
                                lastControl = c2;
                                current = p;
                                break;
                            }
                            case 'Q': {
                                EnsureContour(shape, ref contour, allocator);
                                float2 c = ReadPoint(tokens, ref i, rel, current);
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, c), ApplyTransform(t, p)));
                                lastControl = c;
                                current = p;
                                break;
                            }
                            case 'T': {
                                EnsureContour(shape, ref contour, allocator);
                                float2 c = (lastCmd == 'Q' || lastCmd == 'T') ? 2f * current - lastControl : current;
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, c), ApplyTransform(t, p)));
                                lastControl = c;
                                current = p;
                                break;
                            }
                            case 'A': {
                                EnsureContour(shape, ref contour, allocator);
                                float rx = ReadNum(tokens, ref i);
                                float ry = ReadNum(tokens, ref i);
                                float xRot = ReadNum(tokens, ref i);
                                float largeArc = ReadNum(tokens, ref i);
                                float sweep = ReadNum(tokens, ref i);
                                float2 p = ReadPoint(tokens, ref i, rel, current);
                                using (ArcToCubicsPooled(current, rx, ry, xRot * PI / 180f, largeArc != 0f, sweep != 0f, p, out var arcSegs)) {
                                    foreach (var seg in arcSegs) {
                                        contour.Add(EdgeSegment.Create(
                                            ApplyTransform(t, seg.c0), ApplyTransform(t, seg.c1),
                                            ApplyTransform(t, seg.c2), ApplyTransform(t, seg.c3)));
                                    }
                                }
                                lastControl = current;
                                current = p;
                                break;
                            }
                        }

                        lastCmd = cmdUpper;
                        // Repeat command if next token is a number (implicit repetition)
                    } while (cmdUpper != 'Z' && i < tokens.Count &&
                             float.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out _));
                } else {
                    // Bare number without command — skip (shouldn't happen in valid SVG)
                    i++;
                }
            }
        }

        private static void EnsureContour(Shape shape, ref Contour contour, Allocator allocator) {
            if (contour.edges.IsCreated) return;
            contour = shape.AddContour(allocator);
        }

        private static void CloseContour(Contour contour, float2 current, float2 startPoint, float2x3 t) {
            if (!contour.edges.IsCreated || contour.edges.Length == 0) return;
            if (lengthsq(current - startPoint) > 1e-10f)
                contour.Add(EdgeSegment.Create(ApplyTransform(t, current), ApplyTransform(t, startPoint)));
        }

        // -----------------------------------------------------------------------
        // SVG arc → cubic Bézier conversion
        // -----------------------------------------------------------------------

        private struct CubicBezier {
            public float2 c0, c1, c2, c3;

            public CubicBezier(float2 c0, float2 c1, float2 c2, float2 c3) {
                this.c0 = c0;
                this.c1 = c1;
                this.c2 = c2;
                this.c3 = c3;
            }
        }

        private static IDisposable ArcToCubicsPooled(float2 p1, float rx, float ry, float xRot, bool largeArc, bool sweep, float2 p2, out List<CubicBezier> result) {
            var pool = ListPool<CubicBezier>.Get(out result);
            if (lengthsq(p1 - p2) < 1e-10f) return pool;
            if (rx <= 0 || ry <= 0) {
                result.Add(new CubicBezier(p1, p1, p2, p2));
                return pool;
            }

            sincos(xRot, out float sinP, out float cosP);
            // Step 1: transform to unit circle space
            float2 d = (p1 - p2) * 0.5f;
            float2 x1p = RotateCoordinates(d, sinP, cosP);

            // Ensure radii are large enough
            float2 x1pSquared = x1p * x1p;
            float2 radii = float2(rx, ry);
            float2 radiiSquared = radii * radii;
            float radCheck = csum(x1pSquared / radiiSquared);
            if (radCheck > 1f) {
                radii *= sqrt(radCheck);
                radiiSquared = radii * radii;
            }

            // Step 2: compute center in transformed space
            float num = max(
                0f,
                radiiSquared.x * radiiSquared.y -
                dot(radiiSquared, x1pSquared.yx));
            float den = dot(radiiSquared, x1pSquared.yx);
            float sq = (den > 0 ? sqrt(num / den) : 0f) * ((largeArc == sweep) ? -1f : 1f);
            float2 cp = sq * radii * float2(x1p.y, -x1p.x) / radii.yx;

            // Step 3: compute center in original space
            float2 mid = (p1 + p2) * 0.5f;
            float2 center = RotateCoordinates(cp, -sinP, cosP) + mid;

            // Step 4: compute angles
            float2 u = (x1p - cp) / radii;
            float2 v = (-x1p - cp) / radii;
            float theta1 = Angle(float2(1, 0), u);
            float dTheta = Angle(u, v) % (2f * PI);
            if (!sweep && dTheta > 0) dTheta -= 2f * PI;
            else if (sweep && dTheta < 0) dTheta += 2f * PI;

            // Split into at most 4 segments (≤90° each)
            int segments = max(1, (int)ceil(abs(dTheta) / (PI * 0.5f)));
            float dThSeg = dTheta / segments;
            float tandThSeg = tan(dThSeg * 0.5f);
            float alpha = sin(dThSeg) * (sqrt(4f + 3f * tandThSeg * tandThSeg) - 1f) / 3f;

            float2 prevPt = p1;
            float2 prevDeriv = EllipseDerivative(
                theta1, radii, sinP, cosP);
            for (int s = 0; s < segments; s++) {
                float th2 = theta1 + dThSeg * (s + 1);
                float2 nextPt = (s == segments - 1) ? p2 :
                    EllipsePoint(th2, radii, sinP, cosP, center);
                float2 nextDeriv = EllipseDerivative(
                    th2, radii, sinP, cosP);
                result.Add(new CubicBezier(prevPt, prevPt + alpha * prevDeriv, nextPt - alpha * nextDeriv, nextPt));
                prevPt = nextPt;
                prevDeriv = nextDeriv;
            }
            return pool;
        }

        private static float2 RotateCoordinates(float2 value, float sin, float cos) =>
            float2(
                cos * value.x + sin * value.y,
                -sin * value.x + cos * value.y);

        private static float2 EllipsePoint(
            float angle,
            float2 radii,
            float sinRotation,
            float cosRotation,
            float2 center) {
            sincos(angle, out float sinAngle, out float cosAngle);
            return RotateCoordinates(
                radii * float2(cosAngle, sinAngle),
                -sinRotation,
                cosRotation) + center;
        }

        private static float2 EllipseDerivative(
            float angle,
            float2 radii,
            float sinRotation,
            float cosRotation) {
            sincos(angle, out float sinAngle, out float cosAngle);
            return RotateCoordinates(
                radii * float2(-sinAngle, cosAngle),
                -sinRotation,
                cosRotation);
        }

        private static float Angle(float2 u, float2 v) {
            float duv = dot(u, v);
            float len = sqrt(lengthsq(u) * lengthsq(v));
            float a = acos(clamp(len > 0 ? duv / len : 0f, -1f, 1f));
            return (u.x * v.y - u.y * v.x < 0) ? -a : a;
        }

        // -----------------------------------------------------------------------
        // Tokenization & number parsing helpers
        // -----------------------------------------------------------------------

        private static IDisposable TokenizePathPooled(string d, out List<string> tokens) {
            var pool = ListPool<string>.Get(out tokens);
            // Match command letters or numbers (including scientific notation and sign)
            var matches = pathRegex.Matches(d);
            foreach (Match m in matches)
                tokens.Add(m.Value);
            return pool;
        }

        private static float ReadNum(List<string> tokens, ref int i) {
            if (i >= tokens.Count) return 0f;
            float.TryParse(tokens[i++], NumberStyles.Float, CultureInfo.InvariantCulture, out float v);
            return v;
        }

        private static float2 ReadPoint(List<string> tokens, ref int i, bool rel, float2 current) {
            float x = ReadNum(tokens, ref i);
            float y = ReadNum(tokens, ref i);
            return rel ? current + float2(x, y) : float2(x, y);
        }

        private static IDisposable ParseNumbersPooled(string s, out List<float> result) {
            var pool = ListPool<float>.Get(out result);
            if (string.IsNullOrEmpty(s)) return pool;
            var matches = numberRegex.Matches(s);
            foreach (Match m in matches)
                if (float.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    result.Add(v);
            return pool;
        }

        private static IDisposable ParsePointListPooled(string s, out List<float2> pts) {
            using var numsPool = ParseNumbersPooled(s, out var nums);
            var pool = ListPool<float2>.Get(out pts);
            for (int i = 0; i + 1 < nums.Count; i += 2)
                pts.Add(float2(nums[i], nums[i + 1]));
            return pool;
        }

        private static float ParseAttrFloat(XmlElement el, string attr, float fallback) {
            string v = GetAttr(el, attr);
            return ParseLength(v, fallback);
        }

        private static string GetAttr(XmlElement el, string attr) {
            string v = el.GetAttribute(attr);
            return string.IsNullOrEmpty(v) ? el.GetAttribute(attr, SVGNamespace) : v;
        }
    }
}
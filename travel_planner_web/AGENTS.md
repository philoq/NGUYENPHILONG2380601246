<!-- BEGIN:nextjs-agent-rules -->
# This is NOT the Next.js you know

This version has breaking changes — APIs, conventions, and file structure may all differ from your training data. Read the relevant guide in `node_modules/next/dist/docs/` before writing any code. Heed deprecation notices.
<!-- END:nextjs-agent-rules -->

# Anti-AI Slop Rules
When designing or modifying the UI for this project, you MUST strictly adhere to the following rules to avoid "AI slop" aesthetics:
1. **NO GLASSMORPHISM:** Do NOT use `backdrop-blur`, `.glass`, or translucent panes for cards/panels.
2. **NO GLOW/NEON:** Do NOT use neon glow shadows or generic blue-to-purple gradients. Stick to the provided warm travel color palette (Teal/Ocean).
3. **NO DEFAULT TYPOGRAPHY:** Do NOT use `Inter` or `Roboto`. We use `Playfair Display` for headings and `Quicksand` for body text.
4. **NO BOUNCE ANIMATIONS:** Do NOT add generic `hover:-translate-y-1` or `hover-lift` to cards. Interactions should be meaningful (e.g. changing color, showing a button) rather than just moving elements geometrically.
5. **NO 3-CARD TEMPLATES:** Avoid the generic "3-column grid" layout. Use asymmetric layouts, bento grids, or more contextual arrangements where appropriate.

import 'package:flutter/material.dart';

// =============================================================
// COLOR PALETTE — Design System
// =============================================================
const Color primaryColor      = Color(0xFF2563EB); // Vivid Blue
const Color primaryDarkColor  = Color(0xFF1D4ED8);
const Color primaryLightColor = Color(0xFFEFF6FF);

const Color accentColor   = Color(0xFFF59E0B); // Amber
const Color dangerColor   = Color(0xFFEF4444); // Red
const Color successColor  = Color(0xFF10B981); // Emerald

const Color bgColor       = Color(0xFFF1F5F9); // Slate-100
const Color surfaceColor  = Color(0xFFFFFFFF);
const Color textPrimary   = Color(0xFF0F172A); // Slate-900
const Color textSecondary = Color(0xFF64748B); // Slate-500
const Color borderColor   = Color(0xFFE2E8F0); // Slate-200

// Auth gradient: deep navy → deep blue
const List<Color> authGradient = [Color(0xFF0A1628), Color(0xFF1E3A8A)];

// =============================================================
// SPACING
// =============================================================
const double spaceXS  =  4.0;
const double spaceS   =  8.0;
const double spaceM   = 16.0;
const double spaceL   = 24.0;
const double spaceXL  = 32.0;
const double spaceXXL = 48.0;

// =============================================================
// BORDER RADIUS
// =============================================================
const double radiusS    =  8.0;
const double radiusM    = 12.0;
const double radiusL    = 16.0;
const double radiusXL   = 24.0;
const double radiusFull = 999.0;

// =============================================================
// SHADOWS
// =============================================================
List<BoxShadow> get cardShadow => const [
  BoxShadow(color: Color(0x08000000), blurRadius: 4,  offset: Offset(0, 1)),
  BoxShadow(color: Color(0x0D000000), blurRadius: 16, offset: Offset(0, 4)),
];

List<BoxShadow> get elevatedShadow => const [
  BoxShadow(color: Color(0x14000000), blurRadius:  8, offset: Offset(0, 2)),
  BoxShadow(color: Color(0x1A000000), blurRadius: 24, offset: Offset(0, 8)),
];

// =============================================================
// AVATAR COLORS (cho chữ cái đầu)
// =============================================================
const List<Color> avatarColors = [
  Color(0xFF6366F1), Color(0xFFF59E0B), Color(0xFF10B981),
  Color(0xFFEC4899), Color(0xFF8B5CF6), Color(0xFF14B8A6),
  Color(0xFFF97316), Color(0xFF06B6D4),
];

Color avatarColorFor(String name) {
  if (name.isEmpty) return avatarColors[0];
  return avatarColors[name.codeUnitAt(0) % avatarColors.length];
}
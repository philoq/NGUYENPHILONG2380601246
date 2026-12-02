import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'constants.dart';

// pubspec.yaml cần thêm:
//   google_fonts: ^6.1.0

class AppTheme {
  AppTheme._();

  static ThemeData get light {
    final base = ThemeData(
      useMaterial3: true,
      colorScheme: ColorScheme.fromSeed(
        seedColor: primaryColor,
        brightness: Brightness.light,
        surface: surfaceColor,
      ),
    );

    return base.copyWith(
      scaffoldBackgroundColor: bgColor,

      // ── Typography ─────────────────────────────────────────
      textTheme: GoogleFonts.nunitoTextTheme(base.textTheme).copyWith(
        displayLarge  : GoogleFonts.nunito(fontSize: 32, fontWeight: FontWeight.w800, color: textPrimary),
        displayMedium : GoogleFonts.nunito(fontSize: 28, fontWeight: FontWeight.w800, color: textPrimary),
        headlineLarge : GoogleFonts.nunito(fontSize: 24, fontWeight: FontWeight.w700, color: textPrimary),
        headlineMedium: GoogleFonts.nunito(fontSize: 20, fontWeight: FontWeight.w700, color: textPrimary),
        titleLarge    : GoogleFonts.nunito(fontSize: 18, fontWeight: FontWeight.w700, color: textPrimary),
        titleMedium   : GoogleFonts.nunito(fontSize: 16, fontWeight: FontWeight.w600, color: textPrimary),
        bodyLarge     : GoogleFonts.nunito(fontSize: 15, fontWeight: FontWeight.w400, color: textPrimary),
        bodyMedium    : GoogleFonts.nunito(fontSize: 14, fontWeight: FontWeight.w400, color: textSecondary),
        labelLarge    : GoogleFonts.nunito(fontSize: 14, fontWeight: FontWeight.w700, letterSpacing: 0.2),
        labelSmall    : GoogleFonts.nunito(fontSize: 11, fontWeight: FontWeight.w600, color: textSecondary),
      ),

      // ── AppBar ─────────────────────────────────────────────
      appBarTheme: AppBarTheme(
        backgroundColor: surfaceColor,
        foregroundColor: textPrimary,
        elevation: 0,
        centerTitle: false,
        titleTextStyle: GoogleFonts.nunito(
          fontSize: 20, fontWeight: FontWeight.w800, color: textPrimary,
        ),
        iconTheme: const IconThemeData(color: textPrimary),
        surfaceTintColor: Colors.transparent,
        shadowColor: Colors.black12,
      ),

      // ── ElevatedButton ─────────────────────────────────────
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          backgroundColor: primaryColor,
          foregroundColor: Colors.white,
          elevation: 0,
          minimumSize: const Size.fromHeight(52),
          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
          textStyle: GoogleFonts.nunito(fontSize: 16, fontWeight: FontWeight.w700),
        ),
      ),

      // ── OutlinedButton ─────────────────────────────────────
      outlinedButtonTheme: OutlinedButtonThemeData(
        style: OutlinedButton.styleFrom(
          foregroundColor: primaryColor,
          side: const BorderSide(color: primaryColor, width: 1.5),
          minimumSize: const Size.fromHeight(52),
          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
          textStyle: GoogleFonts.nunito(fontSize: 16, fontWeight: FontWeight.w700),
        ),
      ),

      // ── TextButton ─────────────────────────────────────────
      textButtonTheme: TextButtonThemeData(
        style: TextButton.styleFrom(
          foregroundColor: primaryColor,
          textStyle: GoogleFonts.nunito(fontSize: 14, fontWeight: FontWeight.w700),
        ),
      ),

      // ── InputDecoration ────────────────────────────────────
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: bgColor,
        contentPadding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: spaceM),
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(radiusM),
          borderSide: const BorderSide(color: borderColor, width: 1.5),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(radiusM),
          borderSide: const BorderSide(color: borderColor, width: 1.5),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(radiusM),
          borderSide: const BorderSide(color: primaryColor, width: 2),
        ),
        labelStyle: GoogleFonts.nunito(color: textSecondary, fontWeight: FontWeight.w600),
        hintStyle: GoogleFonts.nunito(color: textSecondary.withValues(alpha: 0.5)),
        floatingLabelStyle: GoogleFonts.nunito(color: primaryColor, fontWeight: FontWeight.w700),
      ),

      // ── Card ───────────────────────────────────────────────
      cardTheme: CardThemeData(
        color: surfaceColor,
        elevation: 0,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusL)),
        margin: EdgeInsets.zero,
      ),

      // ── Chip ───────────────────────────────────────────────
      chipTheme: ChipThemeData(
        backgroundColor: primaryLightColor,
        labelStyle: GoogleFonts.nunito(fontSize: 12, fontWeight: FontWeight.w600, color: primaryColor),
        side: BorderSide.none,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusFull)),
        padding: const EdgeInsets.symmetric(horizontal: spaceS, vertical: spaceXS),
      ),

      // ── Divider ────────────────────────────────────────────
      dividerTheme: const DividerThemeData(color: borderColor, thickness: 1, space: 1),

      // ── BottomNavigationBar ────────────────────────────────
      bottomNavigationBarTheme: BottomNavigationBarThemeData(
        backgroundColor: surfaceColor,
        selectedItemColor: primaryColor,
        unselectedItemColor: textSecondary,
        showUnselectedLabels: false,
        selectedLabelStyle: GoogleFonts.nunito(fontSize: 12, fontWeight: FontWeight.w700),
        elevation: 0,
        type: BottomNavigationBarType.fixed,
      ),

      // ── FloatingActionButton ────────────────────────────────
      floatingActionButtonTheme: const FloatingActionButtonThemeData(
        backgroundColor: primaryColor,
        foregroundColor: Colors.white,
        elevation: 4,
        shape: StadiumBorder(),
      ),

      // ── SnackBar ────────────────────────────────────────────
      snackBarTheme: SnackBarThemeData(
        behavior: SnackBarBehavior.floating,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
        contentTextStyle: GoogleFonts.nunito(fontSize: 14, fontWeight: FontWeight.w600),
      ),
    );
  }
}
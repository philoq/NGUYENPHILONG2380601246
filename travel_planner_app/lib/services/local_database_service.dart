import 'package:sqflite/sqflite.dart';
import 'package:path/path.dart';

class LocalDatabaseService {
  static final LocalDatabaseService _instance = LocalDatabaseService._internal();
  factory LocalDatabaseService() => _instance;
  LocalDatabaseService._internal();

  Database? _database;

  Future<Database> get database async {
    if (_database != null) return _database!;
    _database = await _initDatabase();
    return _database!;
  }

  Future<Database> _initDatabase() async {
    String path = join(await getDatabasesPath(), 'travel_planner_offline.db');
    return await openDatabase(
      path,
      version: 1,
      onCreate: (db, version) async {
        await db.execute('''
          CREATE TABLE Itineraries (
            id INTEGER PRIMARY KEY,
            title TEXT,
            data JSON,
            isSynced INTEGER DEFAULT 1
          )
        ''');
        await db.execute('''
          CREATE TABLE OfflineExpenses (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            itineraryId INTEGER,
            amount REAL,
            description TEXT,
            date TEXT,
            isSynced INTEGER DEFAULT 0
          )
        ''');
      },
    );
  }

  // Example: Save Itinerary for Offline viewing
  Future<void> saveItineraryOffline(int id, String title, String jsonData) async {
    final db = await database;
    await db.insert('Itineraries', {
      'id': id,
      'title': title,
      'data': jsonData,
      'isSynced': 1
    }, conflictAlgorithm: ConflictAlgorithm.replace);
  }

  // Example: Queue an expense to sync later
  Future<void> addOfflineExpense(int itineraryId, double amount, String description) async {
    final db = await database;
    await db.insert('OfflineExpenses', {
      'itineraryId': itineraryId,
      'amount': amount,
      'description': description,
      'date': DateTime.now().toIso8601String(),
      'isSynced': 0
    });
  }

  // Call this when app comes back online
  Future<void> syncOfflineData() async {
    final db = await database;
    final pendingExpenses = await db.query('OfflineExpenses', where: 'isSynced = 0');
    
    for (var _ in pendingExpenses) {
      // 1. Post to API
      // bool success = await ApiService().postExpense(...);
      // 2. If success, update isSynced = 1 or delete row
      /*
      if (success) {
        await db.update('OfflineExpenses', {'isSynced': 1}, where: 'id = ?', whereArgs: [expense['id']]);
      }
      */
    }
  }
}

import 'dart:async';
import 'package:flutter/material.dart';
import 'package:google_maps_flutter/google_maps_flutter.dart';
import 'package:geolocator/geolocator.dart';
import 'package:signalr_netcore/signalr_client.dart';
import '../core/api_config.dart';
import '../core/realtime.dart';
import '../services/secure_storage_service.dart';

class LiveMapTab extends StatefulWidget {
  final int tripId;

  const LiveMapTab({Key? key, required this.tripId}) : super(key: key);

  @override
  State<LiveMapTab> createState() => _LiveMapTabState();
}

class _LiveMapTabState extends State<LiveMapTab> {
  GoogleMapController? _mapController;
  HubConnection? _hubConnection;
  StreamSubscription<Position>? _positionStream;
  
  final Map<String, Marker> _markers = {};
  Position? _currentPosition;
  String _currentUserId = "";
  String _currentUserName = "";


  @override
  void initState() {
    super.initState();
    _initUserInfoAndSignalR();
  }

  Future<void> _initUserInfoAndSignalR() async {
    _currentUserId = await SecureStorageService.getUserId() ?? '';
    _currentUserName = await SecureStorageService.getUsername() ?? '';

    await _initSignalR();
    await _startLocationTracking();
  }

  Future<void> _initSignalR() async {
    // Thay 膽峄昳 IP backend t霉y theo m么i tr瓢峄漬g. M谩y 岷 Android th瓢峄漬g d霉ng 10.0.2.2.
    // V矛 app g峄峣 API qua 10.0.2.2:5004, ch煤ng ta c农ng k岷縯 n峄慽 SignalR 峄?膽贸.
    final serverUrl = ApiConfig.baseUrl.replaceAll('/api', '/locationHub');
    
    _hubConnection = authenticatedHub(serverUrl, 'JoinTripGroup', widget.tripId.toString());

    _hubConnection?.on("ReceiveLocationUpdate", _handleLocationUpdate);

    try {
      await _hubConnection?.start();
      await _hubConnection?.invoke("JoinTripGroup", args: [widget.tripId.toString()]);
      debugPrint("SignalR Connected to TripGroup: ${widget.tripId}");
    } catch (e) {
      debugPrint("Error connecting to SignalR: $e");
    }
  }

  void _handleLocationUpdate(List<Object?>? args) {
    if (args == null || args.length < 4) return;
    
    final userId = args[0] as String;
    final userName = args[1] as String;
    final lat = args[2] as double;
    final lng = args[3] as double;

    if (userId == _currentUserId) return; // B峄?qua v峄?tr铆 c峄 ch铆nh m矛nh do backend g峄璱 l岷

    final markerId = MarkerId(userId);
    final marker = Marker(
      markerId: markerId,
      position: LatLng(lat, lng),
      infoWindow: InfoWindow(title: userName),
      icon: BitmapDescriptor.defaultMarkerWithHue(BitmapDescriptor.hueBlue), // Ng瓢峄漣 kh谩c m脿u xanh
    );

    setState(() {
      _markers[userId] = marker;
    });
  }

  Future<void> _startLocationTracking() async {
    bool serviceEnabled;
    LocationPermission permission;

    serviceEnabled = await Geolocator.isLocationServiceEnabled();
    if (!serviceEnabled) {
      return Future.error('Location services are disabled.');
    }

    permission = await Geolocator.checkPermission();
    if (permission == LocationPermission.denied) {
      permission = await Geolocator.requestPermission();
      if (permission == LocationPermission.denied) {
        return Future.error('Location permissions are denied');
      }
    }
    
    if (permission == LocationPermission.deniedForever) {
      return Future.error('Location permissions are permanently denied, we cannot request permissions.');
    }

    // L岷 v峄?tr铆 hi峄噉 t岷 l岷 膽岷
    _currentPosition = await Geolocator.getCurrentPosition();
    _updateMyMarker(_currentPosition!);
    _sendLocationToServer(_currentPosition!);

    // Di chuy峄僴 camera v峄?v峄?tr铆 hi峄噉 t岷
    if (_mapController != null && _currentPosition != null) {
      _mapController!.animateCamera(CameraUpdate.newLatLngZoom(
        LatLng(_currentPosition!.latitude, _currentPosition!.longitude), 15));
    }

    // L岷痭g nghe thay 膽峄昳 v峄?tr铆
    _positionStream = Geolocator.getPositionStream(
      locationSettings: const LocationSettings(
        accuracy: LocationAccuracy.high,
        distanceFilter: 10, // Ch峄?c岷璸 nh岷璽 khi di chuy峄僴 > 10 m茅t
      ),
    ).listen((Position position) {
      _currentPosition = position;
      _updateMyMarker(position);
      _sendLocationToServer(position);
    });
  }

  void _updateMyMarker(Position position) {
    final markerId = MarkerId(_currentUserId);
    final marker = Marker(
      markerId: markerId,
      position: LatLng(position.latitude, position.longitude),
      infoWindow: InfoWindow(title: "$_currentUserName (Me)"),
      icon: BitmapDescriptor.defaultMarkerWithHue(BitmapDescriptor.hueRed), // Minh mau do
    );
    setState(() {
      _markers[_currentUserId] = marker;
    });
  }

  void _sendLocationToServer(Position position) {
    if (_hubConnection != null && _hubConnection!.state == HubConnectionState.Connected) {
      _hubConnection!.invoke("UpdateLocation", args: [
        widget.tripId.toString(),
        _currentUserId,
        _currentUserName,
        position.latitude,
        position.longitude
      ]);
    }
  }

  @override
  void dispose() {
    _positionStream?.cancel();
    if (_hubConnection != null && _hubConnection!.state == HubConnectionState.Connected) {
      _hubConnection!.invoke("LeaveTripGroup", args: [widget.tripId.toString()]);
      _hubConnection!.stop();
    }
    _mapController?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: _currentPosition == null
          ? const Center(child: CircularProgressIndicator())
          : GoogleMap(
              initialCameraPosition: CameraPosition(
                target: LatLng(_currentPosition!.latitude, _currentPosition!.longitude),
                zoom: 15,
              ),
              onMapCreated: (controller) {
                _mapController = controller;
              },
              markers: Set<Marker>.of(_markers.values),
              myLocationEnabled: true,
              myLocationButtonEnabled: true,
            ),
    );
  }
}


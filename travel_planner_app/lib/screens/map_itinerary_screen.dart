import 'package:flutter/material.dart';
import 'package:google_maps_flutter/google_maps_flutter.dart';
import '../core/constants.dart';

class MapItineraryScreen extends StatefulWidget {
  final String dayTitle;
  final List<dynamic> destinations;

  const MapItineraryScreen({Key? key, required this.dayTitle, required this.destinations}) : super(key: key);

  @override
  State<MapItineraryScreen> createState() => _MapItineraryScreenState();
}

class _MapItineraryScreenState extends State<MapItineraryScreen> {
  final Set<Marker> _markers = {};
  final Set<Polyline> _polylines = {};

  @override
  void initState() {
    super.initState();
    _buildMarkersAndRoutes();
  }

  void _buildMarkersAndRoutes() {
    List<LatLng> points = [];

    for (int i = 0; i < widget.destinations.length; i++) {
      final dest = widget.destinations[i];
      final loc = dest['location'];
      
      if (loc['latitude'] != null && loc['longitude'] != null) {
        final pos = LatLng(loc['latitude'], loc['longitude']);
        points.add(pos);

        // Tạo dấu Pin cho từng điểm
        _markers.add(
          Marker(
            markerId: MarkerId('dest_${dest['destinationId']}'),
            position: pos,
            infoWindow: InfoWindow(
              title: '${i + 1}. ${loc['name']}',
              snippet: 'Dự kiến đến: ${dest['expectedArrivalTime']}',
            ),
            icon: BitmapDescriptor.defaultMarkerWithHue(BitmapDescriptor.hueAzure),
          ),
        );
      }
    }

    // Vẽ đường nối giữa các địa điểm theo thứ tự tham quan
    if (points.isNotEmpty) {
      _polylines.add(
        Polyline(
          polylineId: const PolylineId('route'),
          points: points,
          color: primaryColor,
          width: 5,
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    // Vị trí mặc định là điểm đầu tiên, nếu không có thì lấy đại ở TP.HCM
    LatLng initialPos = _markers.isNotEmpty 
        ? _markers.first.position 
        : const LatLng(10.762622, 106.660172);

    return Scaffold(
      appBar: AppBar(title: Text('Bản đồ ${widget.dayTitle}')),
      body: GoogleMap(
        initialCameraPosition: CameraPosition(target: initialPos, zoom: 14),
        markers: _markers,
        polylines: _polylines,
        myLocationEnabled: true,
        mapType: MapType.normal,
      ),
    );
  }
}
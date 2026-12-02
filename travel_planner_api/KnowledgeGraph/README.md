# Kho tri thức

Các đường dẫn dưới đây tính từ thư mục này. Lệnh chạy từ gốc dự án theo mẫu
`dotnet run --project tests/Phase1.Regression -- <cờ kiểm thử>`.

| Chức năng | Điểm vào | Cờ kiểm thử |
| --- | --- | --- |
| Lõi đồ thị và truy vấn | `Core/KnowledgeGraphService.cs`, `Core/KnowledgeGraphDbContext.cs`, `Core/KgOntology.cs` | `--kg-checks` |
| Thu thập nguồn | `Ingestion/KgIngestionService.cs` | `--kg2-checks` |
| Đối chiếu nguồn và địa chỉ | `Ingestion/Addresses/KgAddressDiscovery.cs`, `Ingestion/Addresses/KgAddressProposalPreview.cs` | `--address-discovery-checks`, `--address-proposal-form-checks` |
| Duyệt trường Photon | `Ingestion/Supplement/KgSupplementReview.cs` | `--kg653-review-checks`, `--kg65-photon-checks` |
| Chất lượng và tự bổ sung | `Ingestion/Quality/KgPlaceQualityService.cs`, `Ingestion/Quality/KgQualityAutoFill.cs` | `--place-quality-checks` |
| Công bố và đồng bộ danh mục | `Publication/KgPublicationService.cs`, `Publication/KgCatalogSynchronizer.cs` | `--kg63-publication-checks`, `--kg52-identity-checks` |
| Giờ mở cửa và điểm tiếp cận | `Operating/KgOperatingReview.cs`, `Operating/KgAccessReview.cs` | `--kg4-checks`, `--kg42-checks` |
| Giá | `Pricing/KgPricingService.cs` | `--kg43-price-checks` |
| Chọn điểm và kiểm tra lịch | `Planner/KgPlannerCandidates.cs`, `Planner/KgPlannerValidation.cs` | `--kg5-candidate-checks`, `--kg45-checks` |
| Vận hành, lịch chạy và lưu giữ | `Operations/KnowledgeMaintenance.cs`, `Ingestion/KgWorkerMonitor.cs`, `Ingestion/KgAddressSchedule.cs`, `Updates/` | `--kg64-operations-checks`, `--address-schedule-checks`, `--worker-host-checks` |

Lịch sử thay đổi cơ sở dữ liệu nằm trong `Migrations/`. Các phiên bản ontology nằm trong `docs/travel-kg-ontology.v*.json` ở gốc dự án.

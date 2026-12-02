using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Migrations;

[DbContext(typeof(TravelPlannerDbContext)), Migration("20261130120000_LinkBookingDeposit")]
public sealed class LinkBookingDeposit : Migration
{
    protected override void Up(MigrationBuilder b)
    {
        b.AddColumn<int>("StayBookingId", "Expenses", nullable: true);
        b.AddColumn<bool>("IsStayBookingCancelled", "Expenses", nullable: false, defaultValue: false);
        b.Sql("""
            WITH matches AS (
                SELECT e.ExpenseId, b.BookingId, b.Status, COUNT(*) OVER (PARTITION BY b.BookingId) AS MatchCount
                FROM dbo.Expenses e
                JOIN dbo.AccommodationBookings b ON b.ItineraryId = e.ItineraryId AND b.UserId = e.PaidByUserId
                WHERE b.ItinerarySyncedAt IS NOT NULL AND e.Category = N'Chỗ ở'
                  AND RIGHT(e.Description, LEN(CONCAT(' (#', b.BookingId, ')'))) = CONCAT(' (#', b.BookingId, ')')
                  AND EXISTS (SELECT 1 FROM dbo.PaymentTransactions t WHERE t.BookingId = b.BookingId
                              AND t.Status = 'Success' AND t.Amount = e.Amount)
            )
            UPDATE e SET StayBookingId = m.BookingId,
                IsStayBookingCancelled = CASE WHEN m.Status = 'Cancelled' THEN 1 ELSE 0 END
            FROM dbo.Expenses e JOIN matches m ON m.ExpenseId = e.ExpenseId
            WHERE m.MatchCount = 1;
            """);
    }

    protected override void Down(MigrationBuilder b)
    {
        b.DropColumn("StayBookingId", "Expenses");
        b.DropColumn("IsStayBookingCancelled", "Expenses");
    }
}

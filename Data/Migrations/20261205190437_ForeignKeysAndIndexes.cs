using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ForeignKeysAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_waiting_events_transport_order_id",
                table: "waiting_events",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_waiting_events_trip_id",
                table: "waiting_events",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_current_driver_id",
                table: "vehicles",
                column: "current_driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_current_trip_id",
                table: "vehicles",
                column: "current_trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_trailer_id",
                table: "vehicles",
                column: "trailer_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_messages_attachment_file_id",
                table: "user_messages",
                column: "attachment_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_messages_sender_user_id",
                table: "user_messages",
                column: "sender_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_trips_active_route_id",
                table: "trips",
                column: "active_route_id");

            migrationBuilder.CreateIndex(
                name: "ix_trips_driver_id",
                table: "trips",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_trips_transport_order_id",
                table: "trips",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_trips_vehicle_id",
                table: "trips",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_trip_routes_trip_id",
                table: "trip_routes",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_stops_transport_order_id",
                table: "transport_stops",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_orders_driver_id",
                table: "transport_orders",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_orders_vehicle_id",
                table: "transport_orders",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_driver_id",
                table: "transport_costs",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_receipt_file_id",
                table: "transport_costs",
                column: "receipt_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_transport_order_id",
                table: "transport_costs",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_trip_id",
                table: "transport_costs",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_vehicle_id",
                table: "transport_costs",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_trailer_assignments_trailer_id",
                table: "trailer_assignments",
                column: "trailer_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_dispatches_driver_id",
                table: "route_dispatches",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_dispatches_trip_id",
                table: "route_dispatches",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_dispatches_trip_route_id",
                table: "route_dispatches",
                column: "trip_route_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_dispatches_vehicle_id",
                table: "route_dispatches",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_country_segments_border_crossing_id",
                table: "route_country_segments",
                column: "border_crossing_id");

            migrationBuilder.CreateIndex(
                name: "ix_route_country_segments_trip_route_id",
                table: "route_country_segments",
                column: "trip_route_id");

            migrationBuilder.CreateIndex(
                name: "ix_operational_alerts_driver_id",
                table: "operational_alerts",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_operational_alerts_trip_id",
                table: "operational_alerts",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_operational_alerts_vehicle_id",
                table: "operational_alerts",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_moderation_requests_trip_id",
                table: "moderation_requests",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_moderation_requests_vehicle_id",
                table: "moderation_requests",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_drivers_current_trip_id",
                table: "drivers",
                column: "current_trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_drivers_current_vehicle_id",
                table: "drivers",
                column: "current_vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_drivers_user_id",
                table: "drivers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_driver_chat_messages_driver_id",
                table: "driver_chat_messages",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_driver_chat_messages_trip_id",
                table: "driver_chat_messages",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_confirmations_transport_order_id",
                table: "delivery_confirmations",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_confirmations_trip_id",
                table: "delivery_confirmations",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_compliance_documents_file_id",
                table: "compliance_documents",
                column: "file_id");

            migrationBuilder.CreateIndex(
                name: "ix_border_crossings_trip_id",
                table: "border_crossings",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_company_id_created_at",
                table: "audit_logs",
                columns: new[] { "company_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.AddForeignKey(
                name: "fk_border_crossings_companies_company_id",
                table: "border_crossings",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_border_crossings_trips_trip_id",
                table: "border_crossings",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_compliance_documents_companies_company_id",
                table: "compliance_documents",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_compliance_documents_stored_files_file_id",
                table: "compliance_documents",
                column: "file_id",
                principalTable: "stored_files",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_compliance_documents_vehicles_vehicle_id",
                table: "compliance_documents",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_delivery_confirmations_companies_company_id",
                table: "delivery_confirmations",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_delivery_confirmations_transport_orders_transport_order_id",
                table: "delivery_confirmations",
                column: "transport_order_id",
                principalTable: "transport_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_delivery_confirmations_trips_trip_id",
                table: "delivery_confirmations",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_driver_chat_messages_companies_company_id",
                table: "driver_chat_messages",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_driver_chat_messages_drivers_driver_id",
                table: "driver_chat_messages",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_driver_chat_messages_trips_trip_id",
                table: "driver_chat_messages",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_asp_net_users_user_id",
                table: "drivers",
                column: "user_id",
                principalTable: "AspNetUsers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_companies_company_id",
                table: "drivers",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_trips_current_trip_id",
                table: "drivers",
                column: "current_trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_vehicles_current_vehicle_id",
                table: "drivers",
                column: "current_vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_moderation_requests_companies_company_id",
                table: "moderation_requests",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_moderation_requests_trips_trip_id",
                table: "moderation_requests",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_moderation_requests_vehicles_vehicle_id",
                table: "moderation_requests",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_operational_alerts_companies_company_id",
                table: "operational_alerts",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_operational_alerts_drivers_driver_id",
                table: "operational_alerts",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_operational_alerts_trips_trip_id",
                table: "operational_alerts",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_operational_alerts_vehicles_vehicle_id",
                table: "operational_alerts",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_route_country_segments_border_crossings_border_crossing_id",
                table: "route_country_segments",
                column: "border_crossing_id",
                principalTable: "border_crossings",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_route_country_segments_companies_company_id",
                table: "route_country_segments",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_route_country_segments_trip_routes_trip_route_id",
                table: "route_country_segments",
                column: "trip_route_id",
                principalTable: "trip_routes",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_route_dispatches_companies_company_id",
                table: "route_dispatches",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_route_dispatches_drivers_driver_id",
                table: "route_dispatches",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_route_dispatches_trip_routes_trip_route_id",
                table: "route_dispatches",
                column: "trip_route_id",
                principalTable: "trip_routes",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_route_dispatches_trips_trip_id",
                table: "route_dispatches",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_route_dispatches_vehicles_vehicle_id",
                table: "route_dispatches",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stored_files_companies_company_id",
                table: "stored_files",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_telematics_links_companies_company_id",
                table: "telematics_links",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trailer_assignments_companies_company_id",
                table: "trailer_assignments",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trailer_assignments_vehicles_trailer_id",
                table: "trailer_assignments",
                column: "trailer_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_trailer_assignments_vehicles_vehicle_id",
                table: "trailer_assignments",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_companies_company_id",
                table: "transport_costs",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_drivers_driver_id",
                table: "transport_costs",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_stored_files_receipt_file_id",
                table: "transport_costs",
                column: "receipt_file_id",
                principalTable: "stored_files",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_transport_orders_transport_order_id",
                table: "transport_costs",
                column: "transport_order_id",
                principalTable: "transport_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_trips_trip_id",
                table: "transport_costs",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_costs_vehicles_vehicle_id",
                table: "transport_costs",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_orders_companies_company_id",
                table: "transport_orders",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_orders_drivers_driver_id",
                table: "transport_orders",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_orders_vehicles_vehicle_id",
                table: "transport_orders",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_stops_companies_company_id",
                table: "transport_stops",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_transport_stops_transport_orders_transport_order_id",
                table: "transport_stops",
                column: "transport_order_id",
                principalTable: "transport_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_trip_routes_companies_company_id",
                table: "trip_routes",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trip_routes_trips_trip_id",
                table: "trip_routes",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_trips_companies_company_id",
                table: "trips",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trips_drivers_driver_id",
                table: "trips",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trips_transport_orders_transport_order_id",
                table: "trips",
                column: "transport_order_id",
                principalTable: "transport_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_trips_trip_routes_active_route_id",
                table: "trips",
                column: "active_route_id",
                principalTable: "trip_routes",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_trips_vehicles_vehicle_id",
                table: "trips",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_user_messages_asp_net_users_recipient_user_id",
                table: "user_messages",
                column: "recipient_user_id",
                principalTable: "AspNetUsers",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_user_messages_asp_net_users_sender_user_id",
                table: "user_messages",
                column: "sender_user_id",
                principalTable: "AspNetUsers",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_user_messages_companies_company_id",
                table: "user_messages",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_user_messages_stored_files_attachment_file_id",
                table: "user_messages",
                column: "attachment_file_id",
                principalTable: "stored_files",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicle_log_entries_companies_company_id",
                table: "vehicle_log_entries",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicle_log_entries_vehicles_vehicle_id",
                table: "vehicle_log_entries",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicle_telematics_companies_company_id",
                table: "vehicle_telematics",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicle_telematics_telematics_links_link_id",
                table: "vehicle_telematics",
                column: "link_id",
                principalTable: "telematics_links",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicle_telematics_vehicles_vehicle_id",
                table: "vehicle_telematics",
                column: "vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicles_companies_company_id",
                table: "vehicles",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicles_drivers_current_driver_id",
                table: "vehicles",
                column: "current_driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicles_trips_current_trip_id",
                table: "vehicles",
                column: "current_trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_vehicles_vehicles_trailer_id",
                table: "vehicles",
                column: "trailer_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_waiting_events_companies_company_id",
                table: "waiting_events",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_waiting_events_transport_orders_transport_order_id",
                table: "waiting_events",
                column: "transport_order_id",
                principalTable: "transport_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_waiting_events_trips_trip_id",
                table: "waiting_events",
                column: "trip_id",
                principalTable: "trips",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_border_crossings_companies_company_id",
                table: "border_crossings");

            migrationBuilder.DropForeignKey(
                name: "fk_border_crossings_trips_trip_id",
                table: "border_crossings");

            migrationBuilder.DropForeignKey(
                name: "fk_compliance_documents_companies_company_id",
                table: "compliance_documents");

            migrationBuilder.DropForeignKey(
                name: "fk_compliance_documents_stored_files_file_id",
                table: "compliance_documents");

            migrationBuilder.DropForeignKey(
                name: "fk_compliance_documents_vehicles_vehicle_id",
                table: "compliance_documents");

            migrationBuilder.DropForeignKey(
                name: "fk_delivery_confirmations_companies_company_id",
                table: "delivery_confirmations");

            migrationBuilder.DropForeignKey(
                name: "fk_delivery_confirmations_transport_orders_transport_order_id",
                table: "delivery_confirmations");

            migrationBuilder.DropForeignKey(
                name: "fk_delivery_confirmations_trips_trip_id",
                table: "delivery_confirmations");

            migrationBuilder.DropForeignKey(
                name: "fk_driver_chat_messages_companies_company_id",
                table: "driver_chat_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_driver_chat_messages_drivers_driver_id",
                table: "driver_chat_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_driver_chat_messages_trips_trip_id",
                table: "driver_chat_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_drivers_asp_net_users_user_id",
                table: "drivers");

            migrationBuilder.DropForeignKey(
                name: "fk_drivers_companies_company_id",
                table: "drivers");

            migrationBuilder.DropForeignKey(
                name: "fk_drivers_trips_current_trip_id",
                table: "drivers");

            migrationBuilder.DropForeignKey(
                name: "fk_drivers_vehicles_current_vehicle_id",
                table: "drivers");

            migrationBuilder.DropForeignKey(
                name: "fk_moderation_requests_companies_company_id",
                table: "moderation_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_moderation_requests_trips_trip_id",
                table: "moderation_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_moderation_requests_vehicles_vehicle_id",
                table: "moderation_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_operational_alerts_companies_company_id",
                table: "operational_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_operational_alerts_drivers_driver_id",
                table: "operational_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_operational_alerts_trips_trip_id",
                table: "operational_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_operational_alerts_vehicles_vehicle_id",
                table: "operational_alerts");

            migrationBuilder.DropForeignKey(
                name: "fk_route_country_segments_border_crossings_border_crossing_id",
                table: "route_country_segments");

            migrationBuilder.DropForeignKey(
                name: "fk_route_country_segments_companies_company_id",
                table: "route_country_segments");

            migrationBuilder.DropForeignKey(
                name: "fk_route_country_segments_trip_routes_trip_route_id",
                table: "route_country_segments");

            migrationBuilder.DropForeignKey(
                name: "fk_route_dispatches_companies_company_id",
                table: "route_dispatches");

            migrationBuilder.DropForeignKey(
                name: "fk_route_dispatches_drivers_driver_id",
                table: "route_dispatches");

            migrationBuilder.DropForeignKey(
                name: "fk_route_dispatches_trip_routes_trip_route_id",
                table: "route_dispatches");

            migrationBuilder.DropForeignKey(
                name: "fk_route_dispatches_trips_trip_id",
                table: "route_dispatches");

            migrationBuilder.DropForeignKey(
                name: "fk_route_dispatches_vehicles_vehicle_id",
                table: "route_dispatches");

            migrationBuilder.DropForeignKey(
                name: "fk_stored_files_companies_company_id",
                table: "stored_files");

            migrationBuilder.DropForeignKey(
                name: "fk_telematics_links_companies_company_id",
                table: "telematics_links");

            migrationBuilder.DropForeignKey(
                name: "fk_trailer_assignments_companies_company_id",
                table: "trailer_assignments");

            migrationBuilder.DropForeignKey(
                name: "fk_trailer_assignments_vehicles_trailer_id",
                table: "trailer_assignments");

            migrationBuilder.DropForeignKey(
                name: "fk_trailer_assignments_vehicles_vehicle_id",
                table: "trailer_assignments");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_companies_company_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_drivers_driver_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_stored_files_receipt_file_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_transport_orders_transport_order_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_trips_trip_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_costs_vehicles_vehicle_id",
                table: "transport_costs");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_orders_companies_company_id",
                table: "transport_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_orders_drivers_driver_id",
                table: "transport_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_orders_vehicles_vehicle_id",
                table: "transport_orders");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_stops_companies_company_id",
                table: "transport_stops");

            migrationBuilder.DropForeignKey(
                name: "fk_transport_stops_transport_orders_transport_order_id",
                table: "transport_stops");

            migrationBuilder.DropForeignKey(
                name: "fk_trip_routes_companies_company_id",
                table: "trip_routes");

            migrationBuilder.DropForeignKey(
                name: "fk_trip_routes_trips_trip_id",
                table: "trip_routes");

            migrationBuilder.DropForeignKey(
                name: "fk_trips_companies_company_id",
                table: "trips");

            migrationBuilder.DropForeignKey(
                name: "fk_trips_drivers_driver_id",
                table: "trips");

            migrationBuilder.DropForeignKey(
                name: "fk_trips_transport_orders_transport_order_id",
                table: "trips");

            migrationBuilder.DropForeignKey(
                name: "fk_trips_trip_routes_active_route_id",
                table: "trips");

            migrationBuilder.DropForeignKey(
                name: "fk_trips_vehicles_vehicle_id",
                table: "trips");

            migrationBuilder.DropForeignKey(
                name: "fk_user_messages_asp_net_users_recipient_user_id",
                table: "user_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_user_messages_asp_net_users_sender_user_id",
                table: "user_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_user_messages_companies_company_id",
                table: "user_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_user_messages_stored_files_attachment_file_id",
                table: "user_messages");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicle_log_entries_companies_company_id",
                table: "vehicle_log_entries");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicle_log_entries_vehicles_vehicle_id",
                table: "vehicle_log_entries");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicle_telematics_companies_company_id",
                table: "vehicle_telematics");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicle_telematics_telematics_links_link_id",
                table: "vehicle_telematics");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicle_telematics_vehicles_vehicle_id",
                table: "vehicle_telematics");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicles_companies_company_id",
                table: "vehicles");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicles_drivers_current_driver_id",
                table: "vehicles");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicles_trips_current_trip_id",
                table: "vehicles");

            migrationBuilder.DropForeignKey(
                name: "fk_vehicles_vehicles_trailer_id",
                table: "vehicles");

            migrationBuilder.DropForeignKey(
                name: "fk_waiting_events_companies_company_id",
                table: "waiting_events");

            migrationBuilder.DropForeignKey(
                name: "fk_waiting_events_transport_orders_transport_order_id",
                table: "waiting_events");

            migrationBuilder.DropForeignKey(
                name: "fk_waiting_events_trips_trip_id",
                table: "waiting_events");

            migrationBuilder.DropIndex(
                name: "ix_waiting_events_transport_order_id",
                table: "waiting_events");

            migrationBuilder.DropIndex(
                name: "ix_waiting_events_trip_id",
                table: "waiting_events");

            migrationBuilder.DropIndex(
                name: "ix_vehicles_current_driver_id",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "ix_vehicles_current_trip_id",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "ix_vehicles_trailer_id",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "ix_user_messages_attachment_file_id",
                table: "user_messages");

            migrationBuilder.DropIndex(
                name: "ix_user_messages_sender_user_id",
                table: "user_messages");

            migrationBuilder.DropIndex(
                name: "ix_trips_active_route_id",
                table: "trips");

            migrationBuilder.DropIndex(
                name: "ix_trips_driver_id",
                table: "trips");

            migrationBuilder.DropIndex(
                name: "ix_trips_transport_order_id",
                table: "trips");

            migrationBuilder.DropIndex(
                name: "ix_trips_vehicle_id",
                table: "trips");

            migrationBuilder.DropIndex(
                name: "ix_trip_routes_trip_id",
                table: "trip_routes");

            migrationBuilder.DropIndex(
                name: "ix_transport_stops_transport_order_id",
                table: "transport_stops");

            migrationBuilder.DropIndex(
                name: "ix_transport_orders_driver_id",
                table: "transport_orders");

            migrationBuilder.DropIndex(
                name: "ix_transport_orders_vehicle_id",
                table: "transport_orders");

            migrationBuilder.DropIndex(
                name: "ix_transport_costs_driver_id",
                table: "transport_costs");

            migrationBuilder.DropIndex(
                name: "ix_transport_costs_receipt_file_id",
                table: "transport_costs");

            migrationBuilder.DropIndex(
                name: "ix_transport_costs_transport_order_id",
                table: "transport_costs");

            migrationBuilder.DropIndex(
                name: "ix_transport_costs_trip_id",
                table: "transport_costs");

            migrationBuilder.DropIndex(
                name: "ix_transport_costs_vehicle_id",
                table: "transport_costs");

            migrationBuilder.DropIndex(
                name: "ix_trailer_assignments_trailer_id",
                table: "trailer_assignments");

            migrationBuilder.DropIndex(
                name: "ix_route_dispatches_driver_id",
                table: "route_dispatches");

            migrationBuilder.DropIndex(
                name: "ix_route_dispatches_trip_id",
                table: "route_dispatches");

            migrationBuilder.DropIndex(
                name: "ix_route_dispatches_trip_route_id",
                table: "route_dispatches");

            migrationBuilder.DropIndex(
                name: "ix_route_dispatches_vehicle_id",
                table: "route_dispatches");

            migrationBuilder.DropIndex(
                name: "ix_route_country_segments_border_crossing_id",
                table: "route_country_segments");

            migrationBuilder.DropIndex(
                name: "ix_route_country_segments_trip_route_id",
                table: "route_country_segments");

            migrationBuilder.DropIndex(
                name: "ix_operational_alerts_driver_id",
                table: "operational_alerts");

            migrationBuilder.DropIndex(
                name: "ix_operational_alerts_trip_id",
                table: "operational_alerts");

            migrationBuilder.DropIndex(
                name: "ix_operational_alerts_vehicle_id",
                table: "operational_alerts");

            migrationBuilder.DropIndex(
                name: "ix_moderation_requests_trip_id",
                table: "moderation_requests");

            migrationBuilder.DropIndex(
                name: "ix_moderation_requests_vehicle_id",
                table: "moderation_requests");

            migrationBuilder.DropIndex(
                name: "ix_drivers_current_trip_id",
                table: "drivers");

            migrationBuilder.DropIndex(
                name: "ix_drivers_current_vehicle_id",
                table: "drivers");

            migrationBuilder.DropIndex(
                name: "ix_drivers_user_id",
                table: "drivers");

            migrationBuilder.DropIndex(
                name: "ix_driver_chat_messages_driver_id",
                table: "driver_chat_messages");

            migrationBuilder.DropIndex(
                name: "ix_driver_chat_messages_trip_id",
                table: "driver_chat_messages");

            migrationBuilder.DropIndex(
                name: "ix_delivery_confirmations_transport_order_id",
                table: "delivery_confirmations");

            migrationBuilder.DropIndex(
                name: "ix_delivery_confirmations_trip_id",
                table: "delivery_confirmations");

            migrationBuilder.DropIndex(
                name: "ix_compliance_documents_file_id",
                table: "compliance_documents");

            migrationBuilder.DropIndex(
                name: "ix_border_crossings_trip_id",
                table: "border_crossings");

            migrationBuilder.DropIndex(
                name: "ix_audit_logs_company_id_created_at",
                table: "audit_logs");
        }
    }
}

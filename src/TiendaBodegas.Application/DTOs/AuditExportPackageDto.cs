namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Portable JSON audit snapshot ready to sync with a standalone audit PC, server, or companion device
/// without interrupting local shared-inventory operations.
/// </summary>
public sealed record AuditExportPackageDto(
    int SchemaVersion,
    DateTime ExportedAtUtc,
    string StationName,
    string BusinessName,
    string CurrencyCode,
    Guid? ScopeEmployeeGuid,
    IReadOnlyList<EmployeeAuditSummaryDto> Employees,
    IReadOnlyList<EmployeeAuditEventDto> Events);

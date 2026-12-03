using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ComboBox option representing either all movement types or a specific <see cref="MovementType"/> filter.
/// </summary>
public sealed record MovementTypeFilterOption(MovementType? Type, string Label);

/// <summary>
/// ComboBox option pairing an optional string filter value with its display label.
/// </summary>
public sealed record StringFilterOption(string? Value, string Label);

/// <summary>
/// ComboBox option representing either all suppliers or a specific supplier filter.
/// </summary>
public sealed record SupplierFilterOption(int? SupplierId, string Label);

/// <summary>
/// ComboBox option representing either all employees or a specific user GUID filter.
/// </summary>
public sealed record EmployeeFilterOption(Guid? UserGuid, string Label);

/// <summary>
/// ComboBox option representing either all payment methods or a specific <see cref="PaymentMethodType"/> filter.
/// </summary>
public sealed record PaymentMethodFilterOption(PaymentMethodType? Method, string Label);

/// <summary>
/// Selectable POS payment method item pairing a <see cref="PaymentMethodType"/> with its Spanish label.
/// </summary>
public sealed record PaymentMethodOption(PaymentMethodType Method, string Label);

/// <summary>
/// Pagination item representing a selectable page number and whether it is currently active.
/// </summary>
public sealed record PageNumberItem(int Number, bool IsCurrent);

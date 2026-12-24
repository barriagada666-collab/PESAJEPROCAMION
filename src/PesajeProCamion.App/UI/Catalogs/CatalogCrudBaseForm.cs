using System.Drawing;
using System.Windows.Forms;
using PesajeProCamion.App.Services;
using PesajeProCamion.App.UI.Theme;
using PesajeProCamion.Data.Repositories;
using PesajeProCamion.Domain.Entities;
using PesajeProCamion.Domain.Security;

namespace PesajeProCamion.App.UI.Catalogs;

/// <summary>Base reutilizable para formularios maestros con barra estándar, búsqueda inline, historial, navegación, RBAC y auditoría.</summary>
public abstract class CatalogCrudBaseForm<TItem> : Form
{
    private readonly AppServices _services;
    private readonly ToolTip _toolTip = new();
    private readonly ToolStrip _toolbar = new();
    private readonly Panel _filterBar = new();
    private readonly TextBox _txtFilter = new();
    private readonly CheckBox _chkSoloActivos = new();
    private readonly Label _lblEstadoBadge = new();
    private readonly Panel _formPanel = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _lblRecord = new();

    private List<TItem> _allItems = [];
    private List<TItem> _items = [];
    private int _currentIndex = -1;
    private bool _isNewRecord;

    protected CatalogCrudBaseForm(AppServices services, string title, int width = 680, int height = 430)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;

        Text = title;
        AppTheme.ConfigureResponsiveDialog(this, width + 50, height + 54, Math.Max(560, width - 60), Math.Max(300, height - 10), resizable: true);
        KeyPreview = true;

        BuildShell();
        Load += async (_, _) => await AppTheme.SafeLoadAsync(this, Text, () => ReloadAsync());
    }

    protected AppServices Services => _services;
    protected Panel FormSurface => _formPanel;
    protected ToolTip Tip => _toolTip;
    protected bool IsNewRecord => _isNewRecord;
    protected IReadOnlyList<TItem> Items => _items;
    protected TItem? CurrentItem => (!_isNewRecord && _currentIndex >= 0 && _currentIndex < _items.Count) ? _items[_currentIndex] : default;
    protected virtual string CatalogEntityKind => string.Empty;
    protected virtual bool GetItemActivo(TItem item) => true;
    protected virtual string GetItemSearchText(TItem item) => GetItemKey(item);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BuildShell()
    {
        _toolbar.GripStyle = ToolStripGripStyle.Hidden;
        _toolbar.BackColor = AppTheme.SurfaceCard;
        _toolbar.Padding = new Padding(6, 4, 6, 4);

        ToolStripButton btnNew = AppTheme.CreateToolButton(AppIcon.Add, "Nuevo", "Crear nuevo registro", AppTheme.AccentEmerald);
        ToolStripButton btnSave = AppTheme.CreateToolButton(AppIcon.Save, "Guardar", "Guardar cambios", AppTheme.NavyPrimary);
        ToolStripButton btnCancel = AppTheme.CreateToolButton(AppIcon.Cancel, "Cancelar", "Descartar cambios");
        ToolStripButton btnDel = AppTheme.CreateToolButton(AppIcon.Delete, "Eliminar", "Eliminar registro actual (o desactivar si tiene tickets)", AppTheme.AccentDanger);
        ToolStripButton btnToggle = AppTheme.CreateToolButton(AppIcon.Toggle, "Act./Desact.", "Activar o desactivar disponibilidad para nuevos pesajes", AppTheme.AccentAmber);
        ToolStripButton btnHistory = AppTheme.CreateToolButton(AppIcon.Audit, "Historial", "Ver historial de pesajes asociados al registro", AppTheme.NavyPrimary);
        ToolStripButton btnList = AppTheme.CreateToolButton(AppIcon.List, "Listar", "Buscar y listar registros");
        ToolStripButton btnFirst = AppTheme.CreateToolButton(AppIcon.First, string.Empty, "Primer registro");
        ToolStripButton btnPrev = AppTheme.CreateToolButton(AppIcon.Prev, string.Empty, "Registro anterior");
        ToolStripButton btnNext = AppTheme.CreateToolButton(AppIcon.Next, string.Empty, "Registro siguiente");
        ToolStripButton btnLast = AppTheme.CreateToolButton(AppIcon.Last, string.Empty, "Último registro");
        ToolStripButton btnClose = AppTheme.CreateToolButton(AppIcon.Power, "Cerrar", "Cerrar ventana");

        btnNew.Click += (_, _) => StartNewRecord();
        btnSave.Click += async (_, _) => await SaveCurrentAsync();
        btnCancel.Click += (_, _) => CancelEdits();
        btnDel.Click += async (_, _) => await DeleteCurrentAsync();
        btnToggle.Click += async (_, _) => await ToggleActiveCurrentAsync();
        btnHistory.Click += async (_, _) => await ShowUsageHistoryCurrentAsync();
        btnList.Click += (_, _) => OpenListSelector();
        btnFirst.Click += (_, _) => MoveTo(0);
        btnPrev.Click += (_, _) => MoveTo(_currentIndex - 1);
        btnNext.Click += (_, _) => MoveTo(_currentIndex + 1);
        btnLast.Click += (_, _) => MoveTo(_items.Count - 1);
        btnClose.Click += (_, _) => Close();

        _toolbar.Items.AddRange([
            btnNew, btnSave, btnCancel, new ToolStripSeparator(),
            btnToggle, btnDel, new ToolStripSeparator(),
            btnList, btnHistory, new ToolStripSeparator(),
            btnFirst, btnPrev, btnNext, btnLast,
            new ToolStripSeparator(), btnClose
        ]);

        // Barra inline de búsqueda y estado Activo/Inactivo
        _filterBar.Dock = DockStyle.Top;
        _filterBar.Height = 38;
        _filterBar.BackColor = AppTheme.BackgroundLight;
        _filterBar.Padding = new Padding(12, 6, 14, 6);

        var filterLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112f));
        filterLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96f));
        filterLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        filterLayout.Controls.Add(new Label
        {
            Text = "Buscar:",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = AppTheme.FontBodyBold,
            ForeColor = AppTheme.NavyDark
        }, 0, 0);

        _txtFilter.Dock = DockStyle.Fill;
        _txtFilter.Font = AppTheme.FontInput;
        _txtFilter.PlaceholderText = "Filtrar catálogo por clave o descripción...";
        _txtFilter.TextChanged += (_, _) => ApplyFilter();
        filterLayout.Controls.Add(_txtFilter, 1, 0);

        _chkSoloActivos.Text = "Solo activos";
        _chkSoloActivos.Checked = true;
        _chkSoloActivos.AutoSize = true;
        _chkSoloActivos.Anchor = AnchorStyles.Left;
        _chkSoloActivos.Margin = new Padding(10, 0, 0, 0);
        _chkSoloActivos.Font = AppTheme.FontBody;
        _chkSoloActivos.CheckedChanged += (_, _) => ApplyFilter();
        filterLayout.Controls.Add(_chkSoloActivos, 2, 0);

        _lblEstadoBadge.Dock = DockStyle.Fill;
        _lblEstadoBadge.TextAlign = ContentAlignment.MiddleCenter;
        _lblEstadoBadge.Font = AppTheme.FontBodyBold;
        _lblEstadoBadge.BackColor = AppTheme.AccentEmerald;
        _lblEstadoBadge.ForeColor = Color.White;
        _lblEstadoBadge.Text = "ACTIVO";
        filterLayout.Controls.Add(_lblEstadoBadge, 3, 0);
        _filterBar.Controls.Add(filterLayout);

        _formPanel.Dock = DockStyle.Fill;
        _formPanel.Padding = new Padding(18);
        _formPanel.AutoScroll = true;

        UniversalContextMenuService.AttachToControl(
            _formPanel,
            () => _services.UsuarioActual,
            [
                new ContextActionSpec
                {
                    Text = "Nuevo Registro",
                    Icon = AppIcon.Add,
                    IconTint = AppTheme.AccentEmerald,
                    Group = 10,
                    RequiredPermission = AccionAutorizacion.AgregarRegistro,
                    ExecuteAsync = _ => { StartNewRecord(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Guardar Cambios",
                    Icon = AppIcon.Save,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 10,
                    IsVisible = _ => PermissionService.EstaAutorizado(_services.UsuarioActual, _isNewRecord ? AccionAutorizacion.AgregarRegistro : AccionAutorizacion.ModificarRegistro),
                    ExecuteAsync = _ => SaveCurrentAsync()
                },
                new ContextActionSpec
                {
                    Text = "Cancelar Edición",
                    Icon = AppIcon.Cancel,
                    IconTint = AppTheme.TextPrimary,
                    Group = 10,
                    ExecuteAsync = _ => { CancelEdits(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Buscar / Listar Catálogo...",
                    Icon = AppIcon.List,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 20,
                    ExecuteAsync = _ => { OpenListSelector(); return Task.CompletedTask; }
                },
                new ContextActionSpec
                {
                    Text = "Ver Historial de Uso",
                    Icon = AppIcon.Audit,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 20,
                    IsVisible = _ => !string.IsNullOrEmpty(CatalogEntityKind) && !_isNewRecord && _currentIndex >= 0 && _currentIndex < _items.Count,
                    ExecuteAsync = _ => ShowUsageHistoryCurrentAsync()
                },
                new ContextActionSpec
                {
                    Text = "Activar / Desactivar Registro",
                    Icon = AppIcon.Toggle,
                    IconTint = AppTheme.AccentAmber,
                    Group = 30,
                    RequiredPermission = AccionAutorizacion.ModificarRegistro,
                    IsVisible = _ => !string.IsNullOrEmpty(CatalogEntityKind) && !_isNewRecord && _currentIndex >= 0 && _currentIndex < _items.Count,
                    ExecuteAsync = _ => ToggleActiveCurrentAsync()
                },
                new ContextActionSpec
                {
                    Text = "Eliminar Registro Actual",
                    Icon = AppIcon.Delete,
                    IconTint = AppTheme.AccentDanger,
                    Group = 30,
                    RequiredPermission = AccionAutorizacion.EliminarRegistro,
                    IsVisible = _ => !_isNewRecord && _currentIndex >= 0 && _currentIndex < _items.Count,
                    ExecuteAsync = _ => DeleteCurrentAsync()
                },
                new ContextActionSpec
                {
                    Text = "Actualizar Catálogo",
                    Icon = AppIcon.Refresh,
                    IconTint = AppTheme.NavyPrimary,
                    Group = 40,
                    ExecuteAsync = _ => ReloadAsync()
                }
            ]);

        _status.BackColor = AppTheme.SurfaceCard;
        _lblRecord.Spring = true;
        _lblRecord.TextAlign = ContentAlignment.MiddleLeft;
        _status.Items.Add(_lblRecord);

        Controls.AddRange([_formPanel, _status, _filterBar, _toolbar]);
    }

    protected Label AddFieldLabel(string text, int x, int y)
    {
        var lbl = new Label
        {
            Text = text,
            Location = new Point(x, y + 3),
            AutoSize = true,
            Font = AppTheme.FontBodyBold,
            ForeColor = AppTheme.TextPrimary
        };
        _formPanel.Controls.Add(lbl);
        return lbl;
    }

    protected TextBox AddTextBox(int x, int y, int width, int maxLength = 40, CharacterCasing casing = CharacterCasing.Normal)
    {
        var tb = new TextBox
        {
            Location = new Point(x, y),
            Width = width,
            MaxLength = maxLength,
            CharacterCasing = casing,
            Font = AppTheme.FontInput
        };
        _formPanel.Controls.Add(tb);
        return tb;
    }

    protected async Task ReloadAsync(string? selectKey = null)
    {
        _allItems = await FetchAllAsync();
        if (!string.IsNullOrEmpty(selectKey))
        {
            TItem? target = _allItems.FirstOrDefault(i => string.Equals(GetItemKey(i), selectKey, StringComparison.OrdinalIgnoreCase));
            if (target is not null && !GetItemActivo(target) && _chkSoloActivos.Checked)
            {
                _chkSoloActivos.Checked = false;
            }
        }
        ApplyFilter(selectKey);
    }

    private void ApplyFilter(string? selectKey = null)
    {
        string term = _txtFilter.Text.Trim();
        bool soloActivos = _chkSoloActivos.Checked;

        IEnumerable<TItem> query = _allItems;
        if (soloActivos && !string.IsNullOrEmpty(CatalogEntityKind))
        {
            query = query.Where(GetItemActivo);
        }
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = query.Where(item => GetItemSearchText(item).Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        _items = query.ToList();

        if (!string.IsNullOrEmpty(selectKey))
        {
            int idx = _items.FindIndex(item => string.Equals(GetItemKey(item), selectKey, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                MoveTo(idx);
                return;
            }
        }

        if (_items.Count > 0)
        {
            MoveTo(0);
        }
        else if (_allItems.Count == 0 && PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.AgregarRegistro))
        {
            StartNewRecord();
        }
        else
        {
            _isNewRecord = false;
            _currentIndex = -1;
            ClearInputs();
            SetKeyEditable(false);
            UpdateStatusBar();
        }
    }

    protected void StartNewRecord()
    {
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.AgregarRegistro))
        {
            MessageBox.Show(this, "No está autorizado para agregar registros.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _isNewRecord = true;
        ClearInputs();
        SetKeyEditable(true);
        _lblEstadoBadge.Text = "NUEVO";
        _lblEstadoBadge.BackColor = AppTheme.NavyPrimary;
        _lblRecord.Text = "Modo: Nuevo registro";
    }

    private void CancelEdits()
    {
        _isNewRecord = false;
        if (_items.Count > 0 && _currentIndex >= 0 && _currentIndex < _items.Count)
        {
            BindItem(_items[_currentIndex]);
            SetKeyEditable(false);
            UpdateStatusBar();
        }
        else
        {
            ClearInputs();
        }
    }

    private void MoveTo(int index)
    {
        if (_items.Count == 0)
        {
            _currentIndex = -1;
            ClearInputs();
            UpdateStatusBar();
            return;
        }
        _isNewRecord = false;
        _currentIndex = Math.Clamp(index, 0, _items.Count - 1);
        BindItem(_items[_currentIndex]);
        SetKeyEditable(false);
        UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        if (_items.Count == 0 || _currentIndex < 0 || _currentIndex >= _items.Count)
        {
            _lblEstadoBadge.Text = "---";
            _lblEstadoBadge.BackColor = AppTheme.TextMuted;
            _lblRecord.Text = _allItems.Count == 0 ? "Sin registros" : $"0 coincidencias de {_allItems.Count} registros";
            return;
        }

        TItem current = _items[_currentIndex];
        bool activo = GetItemActivo(current);
        _lblEstadoBadge.Text = activo ? "ACTIVO" : "INACTIVO";
        _lblEstadoBadge.BackColor = activo ? AppTheme.AccentEmerald : AppTheme.AccentDanger;
        _lblRecord.Text = $"Registro {_currentIndex + 1} de {_items.Count} (Total: {_allItems.Count})  |  Clave: {GetItemKey(current)}  |  Estado: {(activo ? "Activo" : "Inactivo")}";
    }

    private async Task SaveCurrentAsync()
    {
        AccionAutorizacion req = _isNewRecord ? AccionAutorizacion.AgregarRegistro : AccionAutorizacion.ModificarRegistro;
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, req))
        {
            MessageBox.Show(this, "No está autorizado para guardar cambios en este catálogo.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? validationError = ValidateInputs();
        if (!string.IsNullOrEmpty(validationError))
        {
            MessageBox.Show(this, validationError, "Validación", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        TItem entity = BuildEntityFromInputs();
        string key = GetItemKey(entity);
        if (_isNewRecord && _allItems.Any(i => string.Equals(GetItemKey(i), key, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"Ya existe un registro con clave '{key}' en el catálogo.", "Registro Duplicado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await AppTheme.SafeLoadAsync(this, $"Guardar {Text}", async () =>
        {
            await PersistEntityAsync(entity, _services.UsuarioActual?.Id ?? 0);
            _isNewRecord = false;
            await ReloadAsync(key);
            MessageBox.Show(this, "Registro guardado correctamente.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private async Task ToggleActiveCurrentAsync()
    {
        if (string.IsNullOrEmpty(CatalogEntityKind) || _isNewRecord || _currentIndex < 0 || _currentIndex >= _items.Count)
        {
            return;
        }
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ModificarRegistro))
        {
            MessageBox.Show(this, "No está autorizado para cambiar el estado de este catálogo.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        TItem current = _items[_currentIndex];
        string key = GetItemKey(current);
        bool nextActivo = !GetItemActivo(current);
        string verb = nextActivo ? "activar" : "desactivar";
        if (MessageBox.Show(
            this,
            $"¿Desea {verb} el registro '{key}'?\n\nLos registros inactivos no se borran y conservan su historial, pero dejan de aparecer en nuevos pesajes.",
            "Cambiar Estado",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await AppTheme.SafeLoadAsync(this, $"Cambiar Estado {Text}", async () =>
        {
            await _services.Catalogs.SetCatalogActivoAsync(CatalogEntityKind, key, nextActivo, _services.UsuarioActual?.Id ?? 0);
            if (!nextActivo && _chkSoloActivos.Checked)
            {
                _chkSoloActivos.Checked = false;
            }
            await ReloadAsync(key);
        });
    }

    private async Task ShowUsageHistoryCurrentAsync()
    {
        if (string.IsNullOrEmpty(CatalogEntityKind) || _isNewRecord || _currentIndex < 0 || _currentIndex >= _items.Count)
        {
            return;
        }
        string key = GetItemKey(_items[_currentIndex]);
        await AppTheme.SafeLoadAsync(this, $"Historial {Text}", async () =>
        {
            int count = await _services.Catalogs.GetCatalogUsageCountAsync(CatalogEntityKind, key);
            List<CatalogUsageEntry> history = await _services.Catalogs.GetCatalogUsageHistoryAsync(CatalogEntityKind, key, 100);
            ShowUsageHistoryDialog(key, count, history);
        });
    }

    private void ShowUsageHistoryDialog(string key, int totalCount, IReadOnlyList<CatalogUsageEntry> history)
    {
        using var dlg = new Form { Text = $"Historial de Uso — {Text} ({key})" };
        AppTheme.ConfigureResponsiveDialog(dlg, 780, 480, 620, 380, resizable: true);

        var header = new Panel { Dock = DockStyle.Top, Height = 44 };
        header.Paint += (_, e) => AppTheme.PaintTealGradient(e.Graphics, header.ClientRectangle);
        header.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 0, 14, 0),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Font = AppTheme.FontBodyBold,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = $"Clave: {key} — Total operaciones históricas registradas: {totalCount:N0}"
        });

        var grid = new DataGridView { Dock = DockStyle.Fill };
        AppTheme.StyleDataGrid(grid);
        grid.Columns.AddRange([
            new DataGridViewTextBoxColumn { HeaderText = "Folio", FillWeight = 75 },
            new DataGridViewTextBoxColumn { HeaderText = "Fecha", FillWeight = 85 },
            new DataGridViewTextBoxColumn { HeaderText = "Patente", FillWeight = 75 },
            new DataGridViewTextBoxColumn { HeaderText = "Operación", FillWeight = 150 },
            new DataGridViewTextBoxColumn { HeaderText = "Neto (kg)", FillWeight = 85 },
            new DataGridViewTextBoxColumn { HeaderText = "Estado / Origen", FillWeight = 105 }
        ]);
        foreach (CatalogUsageEntry h in history)
        {
            grid.Rows.Add(
                $"N° Folio: {h.Folio:D6}",
                h.Fecha == DateTime.MinValue ? "-" : h.Fecha.ToString("dd-MM-yyyy"),
                h.Patente,
                h.TipoOperacion,
                $"{h.NetoKg:N0}",
                h.Anulado ? $"ANULADO ({h.OrigenTabla})" : h.OrigenTabla);
        }

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = AppTheme.SurfaceCard,
            Padding = new Padding(12, 7, 14, 7)
        };
        var btnClose = new Button { Size = new Size(118, 34) };
        AppTheme.StyleSecondaryButton(btnClose, AppIcon.Cancel, "Cerrar", "Cerrar historial");
        btnClose.Click += (_, _) => dlg.Close();
        footer.Controls.Add(btnClose);

        dlg.Controls.AddRange([grid, footer, header]);
        dlg.ShowDialog(this);
    }

    private async Task DeleteCurrentAsync()
    {
        if (_isNewRecord || _currentIndex < 0 || _currentIndex >= _items.Count)
        {
            return;
        }
        if (!PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.EliminarRegistro))
        {
            MessageBox.Show(this, "No está autorizado para eliminar registros.", "Permisos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        TItem current = _items[_currentIndex];
        string key = GetItemKey(current);
        short actorId = _services.UsuarioActual?.Id ?? 0;

        if (!string.IsNullOrEmpty(CatalogEntityKind))
        {
            int usageCount = await _services.Catalogs.GetCatalogUsageCountAsync(CatalogEntityKind, key);
            if (usageCount > 0)
            {
                DialogResult res = MessageBox.Show(
                    this,
                    $"El registro '{key}' tiene {usageCount:N0} operación(es) histórica(s) asociada(s), por lo que no se puede eliminar físicamente.\n\n¿Desea desactivarlo para ocultarlo de nuevos pesajes conservando el historial?",
                    "Integridad Referencial",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (res == DialogResult.Yes && PermissionService.EstaAutorizado(_services.UsuarioActual, AccionAutorizacion.ModificarRegistro))
                {
                    await AppTheme.SafeLoadAsync(this, $"Desactivar {Text}", async () =>
                    {
                        await _services.Catalogs.SetCatalogActivoAsync(CatalogEntityKind, key, false, actorId);
                        await ReloadAsync(key);
                    });
                }
                return;
            }
        }

        if (MessageBox.Show(this, $"¿Desea eliminar el registro '{key}'?", "Confirmar Eliminación", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await AppTheme.SafeLoadAsync(this, $"Eliminar {Text}", async () =>
        {
            await DeleteByKeyAsync(key, actorId);
            await ReloadAsync();
        });
    }

    private void OpenListSelector()
    {
        TItem? chosen = ShowLookupDialog(_items);
        if (chosen is not null)
        {
            string key = GetItemKey(chosen);
            int idx = _items.FindIndex(i => string.Equals(GetItemKey(i), key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                MoveTo(idx);
            }
        }
    }

    protected abstract Task<List<TItem>> FetchAllAsync();
    protected abstract Task PersistEntityAsync(TItem entity, short usuarioId);
    protected abstract Task DeleteByKeyAsync(string key, short actorId);
    protected abstract string GetItemKey(TItem item);
    protected abstract void ClearInputs();
    protected abstract void BindItem(TItem item);
    protected abstract TItem BuildEntityFromInputs();
    protected abstract string? ValidateInputs();
    protected abstract void SetKeyEditable(bool editable);
    protected abstract TItem? ShowLookupDialog(IReadOnlyList<TItem> items);
}

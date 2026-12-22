namespace CornerTill.Core;

/// <summary>
/// One shop, any number of tills. Each till has its own bill numbers, cash and end of day,
/// so two tills can never give the same number, even when they cannot reach each other.
/// </summary>
public sealed partial class Shop
{
    /// <summary>Which till this computer is. Settings that start with "device." belong to the computer, not to the shop.</summary>
    public long RegisterId => Number("device.register");

    public Register Register => Registers().First(r => r.Id == RegisterId);

    public bool ManyRegisters => _db.Scalar("SELECT COUNT(*) FROM register") > 1;

    public List<Register> Registers(bool enabledOnly = false) => _db.Query("SELECT * FROM register WHERE enabled = 1 OR $1 = 0 ORDER BY id",
        r => new Register { Id = r.Long("id"), Name = r.Text("name"), Enabled = r.Bool("enabled"), IsThis = r.Long("id") == RegisterId }, enabledOnly);

    /// <summary>The number is given once and stays, because it is part of every bill number of that till.</summary>
    public void SaveRegister(Register r)
    {
        r.Name = Need(r.Name, "Enter the register's name.");
        NoTwin("register", r.Id, r.Name, "There is already a register with this name.");
        if (r.Id == RegisterId && !r.Enabled) throw new ShopException("This computer uses this register, so it cannot be switched off here.");
        var (isNew, before) = (r.Id == 0, Was(r.Id, () => Registers(), x => x.Id));
        if (r.Id == 0) r.Id = _db.Insert("INSERT INTO register (name, enabled) VALUES ($1,$2)", r.Name, r.Enabled);
        else _db.Run("UPDATE register SET name=$2, enabled=$3 WHERE id=$1", r.Id, r.Name, r.Enabled);
        Changed("Lists", "Register", isNew, before, r, Facts);
    }

    /// <summary>Makes this computer another till. The old one's day is closed first, or its cash would be left uncounted.</summary>
    public void UseRegister(Register r)
    {
        if (r.Id == RegisterId) return;
        if (Registers(true).All(x => x.Id != r.Id)) throw new ShopException("This register is switched off.");
        if (_db.Scalar("SELECT COUNT(*) FROM pos_order WHERE register_id = $1", RegisterId) > 0)
            throw new ShopException($"{Register.Name} still has open sales. Close them first.");
        if (_db.Scalar("SELECT (SELECT COUNT(*) FROM document WHERE z_id IS NULL AND register_id = $1) + (SELECT COUNT(*) FROM payment WHERE z_id IS NULL AND register_id = $1) " +
                "+ (SELECT COUNT(*) FROM cash_entry WHERE z_id IS NULL AND register_id = $1)", RegisterId) > 0)
            throw new ShopException($"Close the day on {Register.Name} first (End of day).");
        var was = Register.Name;
        Set("device.register", r.Id.ToString());
        Note("Settings", "This computer is another register", $"{was} → {r.Name}");
    }

    public List<NameAmount> ByRegister(DateTime from, DateTime to) => Group("(SELECT g.name FROM register g WHERE g.id = d.register_id)", "d.total", "", from, to);
}
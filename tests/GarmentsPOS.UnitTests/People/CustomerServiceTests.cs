using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.People;

/// <summary>Customer records (PPL-02): codes, one customer per phone number, and who may change credit limits.</summary>
public sealed class CustomerServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        AsManager();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private CustomerService Customers => _host.Scope.ServiceProvider.GetRequiredService<CustomerService>();

    private void AsManager()
    {
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith([Permissions.Parties.CustomersView, Permissions.Parties.CustomersManage, Permissions.Parties.CustomersCreditLimitEdit]);
    }

    private void AsSalesperson()
    {
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith([Permissions.Parties.CustomersView, Permissions.Parties.CustomersManage]);
    }

    private static CustomerInput Input(string name = "Ayesha Siddiqua", string? phone = "01712-345678", decimal limit = 0m) => new()
    {
        Name = name, Phone = phone, Email = "Ayesha@Example.com", Address = "Dhanmondi, Dhaka", CreditLimit = limit,
    };

    private async Task<int> CreateAsync(CustomerInput input)
    {
        var result = await Customers.SaveAsync(null, input, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    [Theory]
    [InlineData("01712-345678", "01712345678")]
    [InlineData("01712 345 678", "01712345678")]
    [InlineData("+880 1712-345678", "01712345678")]
    [InlineData("8801712345678", "01712345678")]
    [InlineData("(02) 9876543", "029876543")]
    [InlineData("  ", null)]
    public void Phone_numbers_are_compared_by_their_digits(string phone, string? key)
    {
        Assert.Equal(key, ContactFormat.PhoneKey(phone));
    }

    [Fact]
    public async Task A_new_customer_gets_the_next_code_and_tidy_details()
    {
        var first = await CreateAsync(Input());
        var second = await CreateAsync(Input("Karim Hasan", "01811-000000"));

        var a = (await Customers.GetDetailsAsync(first, _ct))!;
        var b = (await Customers.GetDetailsAsync(second, _ct))!;
        Assert.Equal(("CUS-0001", "CUS-0002"), (a.Code, b.Code));
        Assert.Equal(("01712-345678", "ayesha@example.com"), (a.Phone, a.Email));
        Assert.Equal("01712345678", await _host.Db.Customers.Where(c => c.Id == first).Select(c => c.PhoneKey).SingleAsync(_ct));
    }

    [Fact]
    public async Task A_phone_number_belongs_to_one_customer_however_it_is_written()
    {
        await CreateAsync(Input());

        var clash = await Customers.SaveAsync(null, Input("Someone Else", "+880 1712 345678"), _ct);

        Assert.Equal("customer.phone_taken", clash.Errors[0].Code);
        Assert.Contains("Ayesha Siddiqua (CUS-0001)", clash.Errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_removed_customer_frees_their_number_but_not_their_code()
    {
        var id = await CreateAsync(Input());
        Assert.True((await Customers.DeleteAsync(id, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var again = await CreateAsync(Input("Ayesha S.", "01712345678"));

        Assert.Equal("CUS-0002", (await Customers.GetDetailsAsync(again, _ct))!.Code);
        Assert.Null(await Customers.GetDetailsAsync(id, _ct));
        Assert.Equal("customer.code_taken", (await Customers.SaveAsync(null, Input("X", null) with { Code = "CUS-0001" }, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task The_database_also_refuses_a_duplicate_phone()
    {
        await CreateAsync(Input());

        _host.Db.Customers.Add(new Domain.People.Customer { CustomerCode = "CUS-9999", FullName = "Racer", PhoneKey = "01712345678" });
        await Assert.ThrowsAsync<DbUpdateException>(() => _host.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Salespeople_add_customers_but_cannot_change_credit_limits()
    {
        AsSalesperson();

        var withLimit = await Customers.SaveAsync(null, Input(limit: 5000m), _ct);
        var id = await CreateAsync(Input());
        AsManager();
        Assert.True((await Customers.SaveAsync(id, Input(limit: 10000m), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        AsSalesperson();
        var raise = await Customers.SaveAsync(id, Input(limit: 20000m), _ct);
        var keep = await Customers.SaveAsync(id, Input("Ayesha Siddiqua Khan", limit: 10000m), _ct);

        Assert.Equal("customer.credit_limit", withLimit.Errors[0].Code);
        Assert.Equal("customer.credit_limit", raise.Errors[0].Code);
        Assert.True(keep.IsSuccess); // other changes are fine while the limit stays the same
        _host.Db.ChangeTracker.Clear();
        var saved = (await Customers.GetDetailsAsync(id, _ct))!;
        Assert.Equal(("Ayesha Siddiqua Khan", 10000m), (saved.Name, saved.CreditLimit));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.001)]
    [InlineData(10_000_001)]
    public async Task Impossible_credit_limits_are_refused(double limit)
    {
        Assert.Equal("customer.credit_limit", (await Customers.SaveAsync(null, Input(limit: (decimal)limit), _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Bad_names_phones_and_emails_are_refused()
    {
        Assert.Equal("customer.name", (await Customers.SaveAsync(null, Input("  "), _ct)).Errors[0].Code);
        Assert.Equal("customer.phone", (await Customers.SaveAsync(null, Input(phone: "call me"), _ct)).Errors[0].Code);
        Assert.Equal("customer.email", (await Customers.SaveAsync(null, Input() with { Email = "not-an-email" }, _ct)).Errors[0].Code);
        Assert.True((await Customers.SaveAsync(null, Input("No Phone", null), _ct)).IsSuccess); // a phone is optional
    }

    [Fact]
    public async Task The_counter_finds_active_customers_by_name_code_or_any_phone_format()
    {
        var ayesha = await CreateAsync(Input());
        await CreateAsync(Input("Ayesha Rahman", "01999-111222"));
        var inactive = await CreateAsync(Input("Ayesha Old", "01555-000111"));
        Assert.True((await Customers.SetActiveAsync(inactive, false, _ct)).IsSuccess);

        var byPhone = await Customers.LookupAsync("+880 1712 345678", _ct);
        var byName = await Customers.LookupAsync("ayesha", _ct);
        var byCode = await Customers.LookupAsync("CUS-0001", _ct);

        Assert.Equal([ayesha], byPhone.Select(c => c.Id));
        Assert.Equal(["Ayesha Rahman", "Ayesha Siddiqua"], byName.Select(c => c.Name));
        Assert.Equal([ayesha], byCode.Select(c => c.Id));
        Assert.Empty(await Customers.LookupAsync("a", _ct)); // too short to search
    }

    [Fact]
    public async Task The_list_searches_and_filters_by_status()
    {
        await CreateAsync(Input());
        var inactive = await CreateAsync(Input("Karim Hasan", "01811-000000"));
        Assert.True((await Customers.SetActiveAsync(inactive, false, _ct)).IsSuccess);

        Assert.Equal(2, (await Customers.ListAsync(new CustomerQuery(), _ct)).TotalCount);
        Assert.Equal(["Karim Hasan"], (await Customers.ListAsync(new CustomerQuery(Status: ActiveFilter.Inactive), _ct)).Items.Select(c => c.Name));
        Assert.Equal(["Karim Hasan"], (await Customers.ListAsync(new CustomerQuery("1811"), _ct)).Items.Select(c => c.Name));
    }
}

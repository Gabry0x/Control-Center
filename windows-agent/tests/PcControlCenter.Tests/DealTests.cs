using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Tests;

/// <summary>Discount codes: only what is written on a page, expired and undatable ones dropped. All shops and codes are invented.</summary>
public sealed class DealTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static DealPage Page(string host, string title, params string[] lines) => new($"https://{host}/pagina", title, string.Join("\n", lines));

    private static DealReport Analyze(params DealPage[] pages) => DealFinder.Analyze("Negozio Finto", pages, Today);

    [Fact]
    public void A_code_comes_with_discount_minimum_spend_new_customers_and_expiry()
    {
        var r = Analyze(Page("buoni.example", "Codici sconto Negozio Finto dicembre 2026",
            "30 € di sconto sul primo ordine", "Spesa minima 90 €, solo nuovi clienti. Valido fino al 6 gennaio.", "Codice sconto: FINTO30"));
        var c = Assert.Single(r.Codes);
        Assert.Equal("FINTO30", c.Code);
        Assert.Equal("30 €", c.Discount);
        Assert.Contains("Spesa minima 90 €", c.Conditions);
        Assert.Contains("Solo nuovi clienti / primo ordine", c.Conditions);
        Assert.Equal(new DateOnly(2027, 1, 6), c.Expires);
        Assert.Equal(DealFinder.Medium, c.Reliability);
    }

    [Fact]
    public void Two_sites_that_agree_make_a_code_reliable_and_each_keeps_its_own_block()
    {
        var a = Page("uno.example", "Negozio Finto coupon dicembre 2026",
            "10% di sconto su tutto", "Codice: DIECI10", "Fino al 31/12/2026",
            "20% di sconto", "Codice: VENTI20", "Scade il 30 dicembre 2026");
        var b = Page("due.example", "Negozio Finto: i codici di dicembre 2026", "10% di sconto", "DIECI10", "Copia il codice");
        var r = Analyze(a, b);
        Assert.Equal(new[] { "DIECI10", "VENTI20" }, r.Codes.Select(c => c.Code));
        Assert.Equal(DealFinder.Good, r.Codes[0].Reliability);
        Assert.Equal(2, r.Codes[0].Sources.Count);
        Assert.Equal(("20%", new DateOnly(2026, 12, 30)), (r.Codes[1].Discount!, r.Codes[1].Expires!.Value));
    }

    [Fact]
    public void Expired_undatable_and_other_shops_codes_are_dropped()
    {
        var r = Analyze(
            Page("uno.example", "Negozio Finto sconti", "5% di sconto", "Codice: VECCHIO5", "Valido fino al 30/11/2026"),
            Page("due.example", "Negozio Finto sconti", "Codice: FORSE15", "15% di sconto"),
            Page("tre.example", "Negozio Finto sconti 2025", "Codice: ANNOSCORSO25"),
            Page("quattro.example", "Negozio Finto dicembre 2026", "Codici scaduti", "Codice: MORTO50"),
            Page("altro.example", "Codici Bottega Diversa dicembre 2026", "Codice: ALTRUI10"));
        Assert.Empty(r.Codes);
        Assert.Equal(4, r.Discarded);
        Assert.StartsWith("Non ho trovato codici sconto sicuri per Negozio Finto.", DealFinder.Summary(r));
    }

    [Theory]
    [InlineData("Offerta su SSD 512GB con il coupon del sito")]
    [InlineData("Scopri il codice SCONTO di oggi")]
    [InlineData("Il codice viene mostrato dopo il clic")]
    [InlineData("Spedizione con codice 123456")]
    public void Words_sizes_and_numbers_are_not_codes(string line) =>
        Assert.Empty(Analyze(Page("uno.example", "Negozio Finto coupon dicembre 2026", line)).Codes);

    [Theory]
    [InlineData("valido fino al 6 gennaio", 2027, 1, 6)]
    [InlineData("scade il 31/12", 2026, 12, 31)]
    [InlineData("dal 1 al 15 dicembre 2026", 2026, 12, 15)]
    [InlineData("fino al 30 novembre", 2026, 11, 30)]
    public void Expiry_dates_in_italian(string text, int y, int m, int d) => Assert.Equal(new DateOnly(y, m, d), DealFinder.Expiry(text, Today));

    [Fact]
    public async Task The_model_on_the_pc_can_point_at_a_code_but_not_invent_one()
    {
        var page = Page("uno.example", "Negozio Finto dicembre 2026", "12% con la parola NATALE12 da 40 euro", "Fino al 31 dicembre");
        var said = await DealFinder.AskAsync(new[] { page with { Text = "Coupon di oggi\n" + page.Text } },
            (_, _, _) => Task.FromResult<string?>("""{"NATALE12":"da 40 euro di spesa","INVENTATO99":"sempre valido"}"""), default);
        var r = DealFinder.Analyze("Negozio Finto", new[] { page }, Today, said);
        var c = Assert.Single(r.Codes);
        Assert.Equal("NATALE12", c.Code);
        Assert.Equal(new[] { "da 40 euro di spesa" }, c.Conditions);

        // A number that the page does not have: the sentence is not used.
        var wrong = DealFinder.Analyze("Negozio Finto", new[] { page }, Today, new Dictionary<string, string> { ["NATALE12"] = "da 10 euro" });
        Assert.DoesNotContain("da 10 euro", Assert.Single(wrong.Codes).Conditions);
    }

    [Fact]
    public async Task Without_a_model_the_search_still_answers()
    {
        var said = await DealFinder.AskAsync(new[] { Page("uno.example", "x", "Codice: ABCD10") },
            (_, _, _) => throw new InvalidOperationException("Strata non è pronta"), default);
        Assert.Null(said);
    }

    [Fact]
    public void Offers_without_a_code_need_a_date_or_a_fresh_page()
    {
        var r = Analyze(Page("www.negoziofinto.com", "Negozio Finto", "Saldi di fine anno fino al 50% su articoli selezionati, fino al 31 dicembre"),
            Page("uno.example", "Negozio Finto sconti", "Offerta: sconto del 70% su tutto il catalogo del negozio"));
        var o = Assert.Single(r.Offers);
        Assert.Equal("negoziofinto.com", o.Source);
        Assert.Equal(new DateOnly(2026, 12, 31), o.Expires);
    }

    [Fact]
    public void Only_the_shop_name_goes_into_the_search()
    {
        Assert.Null(DealFinder.CleanShop("scrivi a nome@example.com"));
        Assert.Null(DealFinder.CleanShop("negozio 1234567890"));
        Assert.Equal("Negozio Finto", DealFinder.CleanShop(" \"Negozio Finto\"! "));
        Assert.Equal(new[] { "codice sconto Temu dicembre 2026", "Temu offerte dicembre 2026" },
            DealFinder.Queries("Temu", new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero)));
        Assert.True(DealFinder.Official("AliExpress", "https://it.aliexpress.com/x"));
        Assert.False(DealFinder.Official("Temu", "https://temu.coupon.example/x"));
    }

    [Fact]
    public void Lines_keep_short_codes_and_those_on_buttons()
    {
        var (_, text) = HttpPageReader.ExtractLines("<html><title>t</title><article><p>A</p></article><div><button data-clipboard-text=\"BOTTONE10\">Mostra</button></div><p>FINTO30</p></html>");
        Assert.Contains("codice sconto BOTTONE10", text.Split('\n'));
        Assert.Contains("FINTO30", text.Split('\n'));
    }

    [Theory]
    [InlineData("cercami codici sconto per Temu", "Temu")]
    [InlineData("Aurora, ci sono offerte su AliExpress?", "AliExpress")]
    [InlineData("mi trovi un buono sconto di Zalando in questo periodo", "Zalando")]
    [InlineData("sto comprando su Temu, cercami dei coupon", "Temu")]
    public void Asking_for_codes_is_answered_by_the_pc(string said, string shop)
    {
        var plan = IntentRouter.Route(said);
        Assert.Equal(IntentKind.Deals, plan?.Kind);
        Assert.Equal(shop, plan!.Steps[0].Args["shop"]!.ToString());
    }

    [Theory]
    [InlineData("cerca offerte di lavoro")]
    [InlineData("mi servono codici sconto")]
    [InlineData("cercami un codice sconto per un regalo a mia sorella")]
    [InlineData("come funziona il codice sconto?")]
    public void Other_requests_go_to_the_ai(string said) => Assert.NotEqual(IntentKind.Deals, IntentRouter.Route(said)?.Kind);
}

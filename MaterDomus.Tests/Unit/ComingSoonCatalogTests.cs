using System.Text.Json;
using Bunit;
using MaterDomus.Web.Helpers;
using MaterDomus.Web.Models;
using MaterDomus.Web.Services;
using MaterDomus.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MaterDomus.Tests.Unit;

/// <summary>
/// Comportamento "Em breve" da Linha Flow: catálogo completo visível,
/// CTA Amazon só para itens disponíveis, flag <c>comingSoon</c> reativa a compra.
/// </summary>
public class ComingSoonCatalogTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MaterDomus.Web.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Raiz do repositório não encontrada.");
    }

    private static List<Product> LoadCatalog()
    {
        var jsonPath = Path.Combine(FindRepoRoot(), "wwwroot", "data", "products.json");
        var products = JsonSerializer.Deserialize<List<Product>>(File.ReadAllText(jsonPath), WebJsonOptions);
        Assert.NotNull(products);
        return products!;
    }

    private static Bunit.TestContext CreateContext()
    {
        var ctx = new Bunit.TestContext();
        ctx.Services.AddScoped<FavoritesService>();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    private static Product Make(
        string amazonUrl = "https://www.amazon.com.br/dp/B0GKPPS5YH?m=A20TN3HCSY6KZV",
        bool comingSoon = false,
        string id = "prod-1",
        string name = "Produto Teste") =>
        new(
            Id: id,
            Name: name,
            Description: "Descrição de teste.",
            ImageUrl: "images/placeholder-product.png",
            Category: "Lavanderia",
            Price: 39.90m,
            AmazonUrl: amazonUrl,
            ComingSoon: comingSoon);

    private static readonly string[] SellerAmazonTitles =
    {
        "Ou Dispenser Quadrado 1L Branco Linha Flow",
        "Ou Escova de limpeza multiuso Bege Linha Flow",
        "Ou Borrifador Multiuso 500ml Bege Linha Flow",
        "Ou Rodo Multiuso Bege Linha Flow",
        "Ou Dispenser Quadrado 1,5L Branco Linha Flow",
        "Ou Organizador de Parede e Armário Branco Linha Flow",
        "Ou Organizador de Parede para Sacolas Bege Linha Flow",
        "Ou Rodo Bege Linha Flow",
        "Ou Pano para Chão de Microfibra Chumbo Linha Flow",
        "Ou Kit 3 Panos Microfibra Multiuso Mesclado Linha Flow",
        "Ou Borrifador Multiuso 350ml Bege Linha Flow",
        "Ou Borrifador Multiuso 750ml Bege Linha Flow",
        "Ou Organizador de Parede para Sacolas Chumbo Linha Flow"
    };

    private static readonly string[] ForbiddenCatalogNames =
    {
        "Escova de piso",
        "2,3L",
        "Cesto",
        "Organizador multiuso Ou 8L",
        "Kit borrifador e panos"
    };

    /// <summary>
    /// ASINs com FBA Available = 0 no Seller Central BR em 2026-12-29 (~15:53 BRT).
    /// Continuam Em breve. B0CZTTSHB7 voltou a este grupo nessa leitura
    /// (Available 0; de manhã ainda havia 1 unidade, agora só reservado).
    /// </summary>
    private static readonly string[] UnavailableAsins =
    {
        "B0CZTTSHB7",
        "B0CZTTVLWK",
        "B0GKPZMCYZ",
        "B0GKQ4VVPQ",
        "B0GKPQ99R8",
        "B0F8PWY3M5",
        "B0FXBN7SCB",
        "B0G634V2NB"
    };

    /// <summary>
    /// Listings com FBA Available &gt; 0 em 2026-12-29 (~15:53 BRT).
    /// Preços publicados em 15/12/2026 não mudam nesta sincronização:
    /// B0GKPPS5YH R$ 38,92 (Available 33) e B0CZTTRFQR R$ 19,90 (Available 47).
    /// B0CZTTSHB7 (R$ 24,49), B0CZTTVLWK (R$ 18,20) e B0GKPZMCYZ (R$ 36,00)
    /// permanecem no JSON, Em breve.
    /// </summary>
    private static readonly (string Asin, string Id, decimal Price)[] BuyableListings =
    {
        ("B0GKPPS5YH", "dispenser-flow-quadrado-branco-001", 38.92m),
        ("B0CZTTRFQR", "escova-limpeza-multiuso-bege-b0czttrfqr", 19.90m)
    };

    private static string MerchantUrl(string asin) =>
        $"https://www.amazon.com.br/dp/{asin}?m=A20TN3HCSY6KZV";

    private static Product FindByAsin(IEnumerable<Product> products, string asin)
    {
        var match = products.SingleOrDefault(p =>
            p.AmazonUrl.Contains(asin, StringComparison.OrdinalIgnoreCase)
            || p.Id.Contains(asin, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(match);
        return match!;
    }

    [Fact]
    public void Catalog_MatchesSellerCentralListings_ExactlyTen()
    {
        var products = LoadCatalog();

        Assert.Equal(13, products.Count);
        Assert.Equal(SellerAmazonTitles, products.Select(p => p.Name).ToArray());

        foreach (var forbidden in ForbiddenCatalogNames)
        {
            Assert.DoesNotContain(products, p =>
                p.Name.Contains(forbidden, StringComparison.OrdinalIgnoreCase)
                || p.Id.Contains(forbidden.Replace(" ", "-"), StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Catalog_FbaAvailableListingsHaveAmazonCta_ComingSoonHaveEmptyUrl()
    {
        var products = LoadCatalog();
        var available = products.Where(ProductHelpers.ShowAmazonCta).ToList();

        Assert.Equal(2, available.Count);
        Assert.Equal(
            BuyableListings.Select(b => b.Id).OrderBy(id => id, StringComparer.Ordinal),
            available.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal));

        foreach (var listing in BuyableListings)
        {
            var product = available.Single(p => p.Id == listing.Id);
            Assert.False(product.ComingSoon);
            Assert.Equal(MerchantUrl(listing.Asin), product.AmazonUrl);
            Assert.Equal(listing.Price, product.Price);
        }

        Assert.Equal(11, products.Count(p => p.ComingSoon));
        foreach (var comingSoon in products.Where(p => p.ComingSoon))
        {
            Assert.True(string.IsNullOrEmpty(comingSoon.AmazonUrl),
                $"Item '{comingSoon.Id}' está Em breve e não deve ter amazonUrl preenchida.");
            Assert.False(ProductHelpers.ShowAmazonCta(comingSoon));
        }
    }

    [Fact]
    public void Catalog_2026_12_29_LiberatesOnlyFbaAvailableListings()
    {
        var products = LoadCatalog();

        // Compráveis ficam primeiro no JSON. B0CZTTSHB7 passa para o início
        // do grupo Em breve; a partição usa só comingSoon, sem ASIN.
        var firstComingSoon = products.FindIndex(p => p.ComingSoon);
        Assert.Equal(BuyableListings.Length, firstComingSoon);
        Assert.All(products.Take(firstComingSoon), p => Assert.False(p.ComingSoon));
        Assert.All(products.Skip(firstComingSoon), p => Assert.True(p.ComingSoon));

        Assert.Equal("escova-limpeza-multiuso-bege-b0czttrfqr", products[1].Id);
        Assert.False(products[1].ComingSoon);
        Assert.Equal(MerchantUrl("B0CZTTRFQR"), products[1].AmazonUrl);
        Assert.Equal(19.90m, products[1].Price);

        Assert.Equal("borrifador-500ml-bege-b0czttshb7", products[2].Id);
        Assert.True(products[2].ComingSoon);
        Assert.Equal("", products[2].AmazonUrl);
        Assert.Equal(24.49m, products[2].Price);

        Assert.Equal("rodo-multiuso-bege-b0czttvlwk", products[3].Id);
        Assert.True(products[3].ComingSoon);
        Assert.Equal("", products[3].AmazonUrl);
        Assert.Equal(18.20m, products[3].Price);

        Assert.Equal("dispenser-quadrado-1-5l-branco-b0gkpzmcyz", products[4].Id);
        Assert.True(products[4].ComingSoon);
        Assert.Equal("", products[4].AmazonUrl);
        Assert.Equal(36.00m, products[4].Price);

        var (availablePartition, comingSoonPartition) = ProductHelpers.PartitionByAvailability(products);
        Assert.Equal(BuyableListings.Select(b => b.Id).ToArray(), availablePartition.Select(p => p.Id).ToArray());
        Assert.Equal("borrifador-500ml-bege-b0czttshb7", comingSoonPartition[0].Id);
        Assert.Equal(11, comingSoonPartition.Count);
        Assert.All(comingSoonPartition.TakeLast(3), p => Assert.True(string.IsNullOrEmpty(p.Asin)));
        Assert.All(comingSoonPartition.SkipLast(3), p => Assert.False(string.IsNullOrEmpty(p.Asin)));

        foreach (var listing in BuyableListings)
        {
            var product = FindByAsin(products, listing.Asin);
            Assert.Equal(listing.Id, product.Id);
            Assert.False(product.ComingSoon);
            Assert.Equal(MerchantUrl(listing.Asin), product.AmazonUrl);
            Assert.True(ProductHelpers.ShowAmazonCta(product));
            Assert.Equal(listing.Price, product.Price);
        }

        foreach (var asin in UnavailableAsins)
        {
            var product = FindByAsin(products, asin);
            Assert.True(product.ComingSoon,
                $"ASIN {asin} ({product.Id}) não é FBA Available > 0 e deve permanecer Em breve.");
            Assert.True(string.IsNullOrEmpty(product.AmazonUrl),
                $"ASIN {asin} ({product.Id}) não deve ter amazonUrl até Available > 0.");
            Assert.False(ProductHelpers.ShowAmazonCta(product));
        }
    }

    [Fact]
    public void CatalogMeta_RecordsSellerCentralCuradoria_2026_11_30()
    {
        var metaPath = Path.Combine(FindRepoRoot(), "wwwroot", "data", "catalog-meta.json");
        Assert.True(File.Exists(metaPath), "catalog-meta.json é o registro publicado da curadoria.");

        using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
        var root = doc.RootElement;

        Assert.Equal("2026-11-30", root.GetProperty("curatedAt").GetString());
        Assert.Equal(
            "https://www.amazon.com.br/s?me=A20TN3HCSY6KZV&marketplaceID=A2Q3Y263D00KWC",
            root.GetProperty("sourceUrl").GetString());
        Assert.Equal(13, root.GetProperty("productCount").GetInt32());
        Assert.Equal(13, LoadCatalog().Count);
    }

    [Fact]
    public void Catalog_EveryProductHasDedicatedPhotoAsset()
    {
        var products = LoadCatalog();
        var wwwroot = Path.Combine(FindRepoRoot(), "wwwroot");

        Assert.NotEmpty(products);
        foreach (var product in products)
        {
            Assert.False(
                string.Equals(product.ImageUrl, "images/placeholder-product.png", StringComparison.OrdinalIgnoreCase),
                $"Produto '{product.Id}' ainda aponta para o placeholder genérico.");
            Assert.False(string.IsNullOrWhiteSpace(product.ImageUrl));

            var physical = Path.Combine(
                wwwroot,
                product.ImageUrl.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));
            Assert.True(File.Exists(physical), $"Arquivo ausente para '{product.Id}': {physical}");
            Assert.True(new FileInfo(physical).Length > 4000, $"Imagem de '{product.Id}' parece vazia ({physical}).");
        }
    }

    [Fact]
    public void ProductDetail_RendersProductImage()
    {
        using var ctx = CreateContext();
        var product = Make(comingSoon: false, name: "Dispenser Quadrado Flow 1L") with
        {
            LifestyleImages =
            [
                new ProductLifestyleImage(
                    "images/products/dispenser-flow-quadrado-branco-001-ambientada-1.webp",
                    "Dispenser ambientado na bancada")
            ]
        };
        var cut = ctx.RenderComponent<ProductDetail>(p => p
            .Add(c => c.Product, product)
            .Add(c => c.IsOpen, true));

        var img = cut.Find("img.product-detail__image");
        Assert.Equal(
            "images/products/dispenser-flow-quadrado-branco-001-ambientada-1.webp",
            img.GetAttribute("src"));
        Assert.Equal("Dispenser ambientado na bancada", img.GetAttribute("alt"));
    }

    [Fact]
    public void Catalog_Dispenser1L_UsesOwnerPriceFrom_2026_12_15()
    {
        var dispenser = LoadCatalog().Single(p => p.Id == "dispenser-flow-quadrado-branco-001");
        // Decisão do dono em 15/12/2026. A página Amazon da MATER DOMUS ainda mostrava R$ 39,50.
        Assert.Equal(38.92m, dispenser.Price);
    }

    [Fact]
    public void ProductCard_ComingSoon_ShowsBadgeAndHidesAmazonCta()
    {
        using var ctx = CreateContext();
        var product = Make(amazonUrl: "", comingSoon: true, name: "Rodo Linha Flow");
        var cut = ctx.RenderComponent<ProductCard>(p => p.Add(c => c.Product, product));

        Assert.Empty(cut.FindAll("a.product-card__amazon-btn"));
        Assert.Equal("Em breve", cut.Find(".product-card__badge").TextContent.Trim());
        Assert.Equal("Disponível em breve na Amazon",
            cut.Find(".product-card__coming-soon").TextContent.Trim());
    }

    [Fact]
    public void ProductCard_ComingSoonWithPrefillUrl_StillHidesAmazonCta()
    {
        using var ctx = CreateContext();
        var product = Make(comingSoon: true);
        var cut = ctx.RenderComponent<ProductCard>(p => p.Add(c => c.Product, product));

        Assert.Empty(cut.FindAll("a.product-card__amazon-btn"));
        Assert.Single(cut.FindAll(".product-card__badge"));
    }

    [Fact]
    public void ProductCard_Available_ShowsAmazonCtaAndNoStatusBadge()
    {
        using var ctx = CreateContext();
        var product = Make(comingSoon: false);
        var cut = ctx.RenderComponent<ProductCard>(p => p.Add(c => c.Product, product));

        var cta = cut.Find("a.product-card__amazon-btn");
        Assert.Equal(product.AmazonUrl, cta.GetAttribute("href"));
        Assert.Equal("Comprar na Amazon", cta.TextContent.Trim());
        Assert.Empty(cut.FindAll(".product-card__badge"));
        Assert.Contains("product-card--available", cut.Find("article.product-card").GetAttribute("class"));
    }

    [Fact]
    public void ProductDetail_ComingSoon_ShowsBadgeAndHidesAmazonCta()
    {
        using var ctx = CreateContext();
        var product = Make(amazonUrl: "", comingSoon: true, name: "Borrifador Linha Flow");
        var cut = ctx.RenderComponent<ProductDetail>(p => p
            .Add(c => c.Product, product)
            .Add(c => c.IsOpen, true));

        Assert.Empty(cut.FindAll("a.product-detail__amazon-btn"));
        Assert.Equal("Em breve", cut.Find(".product-detail__badge").TextContent.Trim());
        Assert.Equal("Disponível em breve na Amazon",
            cut.Find(".product-detail__coming-soon").TextContent.Trim());
    }

    [Fact]
    public void ProductDetail_Available_ShowsAmazonCta()
    {
        using var ctx = CreateContext();
        var product = Make(comingSoon: false);
        var cut = ctx.RenderComponent<ProductDetail>(p => p
            .Add(c => c.Product, product)
            .Add(c => c.IsOpen, true));

        var cta = cut.Find("a.product-detail__amazon-btn");
        Assert.Equal("Comprar na Amazon", cta.TextContent.Trim());
        Assert.Empty(cut.FindAll(".product-detail__badge"));
    }

    [Fact]
    public void FlippingComingSoonFalse_WithValidAmazonUrl_ReenablesCta()
    {
        var restocked = Make(comingSoon: true) with { ComingSoon = false };

        Assert.True(ProductHelpers.ShowAmazonCta(restocked));

        using var ctx = CreateContext();
        var cut = ctx.RenderComponent<ProductCard>(p => p.Add(c => c.Product, restocked));
        Assert.Single(cut.FindAll("a.product-card__amazon-btn"));
        Assert.Empty(cut.FindAll(".product-card__badge"));
    }

    [Fact]
    public void DisplayImageUrl_UsesPlaceholderWhenMissing()
    {
        Assert.Equal("images/placeholder-product.png", ProductHelpers.DisplayImageUrl(null));
        Assert.Equal("images/placeholder-product.png", ProductHelpers.DisplayImageUrl(""));
        Assert.Equal("images/placeholder-product.png", ProductHelpers.DisplayImageUrl("   "));
        Assert.Equal("images/products/foo.jpg", ProductHelpers.DisplayImageUrl("images/products/foo.jpg"));
    }

    [Fact]
    public void ProductDetail_EmptyImageUrl_StillRendersPlaceholderImage()
    {
        using var ctx = CreateContext();
        var product = Make(name: "Produto sem foto") with { ImageUrl = "" };
        var cut = ctx.RenderComponent<ProductDetail>(p => p
            .Add(c => c.Product, product)
            .Add(c => c.IsOpen, true));

        var img = cut.Find("img.product-detail__image");
        Assert.Equal("images/placeholder-product.png", img.GetAttribute("src"));
        Assert.Contains("images/placeholder-product.png", img.GetAttribute("onerror"));
        Assert.NotNull(cut.Find(".product-detail__meta"));
    }

    [Fact]
    public void ProductCard_ComingSoon_UsesComingSoonModifierClass()
    {
        using var ctx = CreateContext();
        var cut = ctx.RenderComponent<ProductCard>(p =>
            p.Add(c => c.Product, Make(amazonUrl: "", comingSoon: true)));

        Assert.Contains("product-card--coming-soon", cut.Find("article.product-card").GetAttribute("class"));
    }

    [Fact]
    public void CopyGenerator_ComingSoon_EndsWithSoftAvailabilityCopy()
    {
        var comingSoon = ProductCopyGenerator.Generate(Make(comingSoon: true));
        var available = ProductCopyGenerator.Generate(Make(comingSoon: false));

        Assert.NotNull(comingSoon);
        Assert.EndsWith("Disponível em breve na Amazon.", comingSoon);
        Assert.DoesNotContain("Garanta o seu agora", comingSoon);

        Assert.NotNull(available);
        Assert.EndsWith("Garanta o seu agora e aproveite!", available);
    }
}

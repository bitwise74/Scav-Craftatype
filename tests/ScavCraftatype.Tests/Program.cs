using System;
using System.Collections.Generic;
using System.Linq;
using ScavCraftatype.Core;

internal static class Program
{
    private static int failures;

    private static int Main()
    {
        Run("steps are dependency-first", StepOrder);
        Run("shared raw material is summed", SharedRawMaterial);
        Run("recipe yield rounds up", RecipeYield);
        Run("reusable tool is not raw material", ReusableTool);
        Run("tool quality resolves to an item", ResolvedToolItem);
        Run("consumed quality resolves to provider", ConsumedQualityProvider);
        Run("consumed quality provider expands", ConsumedQualityExpands);
        Run("stop-at keeps fundamental item raw", StopAtFundamental);
        Run("existing intermediate skips its recipe", AvailableIntermediate);
        Run("existing raw does not reduce raw need", AvailableRaw);
        Run("liquid goal and liquid ingredient", LiquidGoal);
        Run("highest condition floor wins", ConditionFloor);
        Run("cycles terminate with a warning", Cycle);
        Run("unselected cyclic alternative does not warn", UnselectedCycleNoWarning);
        Run("cheapest recipe is chosen", CheapestRecipe);
        Run("crafted liquid is not 100x too cheap", CraftedLiquidCost);
        Run("recipe choice accounts for batch count", UnequalYieldBatch);
        Run("specific tool is aggregated once", SpecificTool);
        Run("quality tool keeps the highest level", QualityTool);
        Run("shared intermediate combines with yield", SharedIntermediateYield);
        Run("cost table does not stop expansion", CostTableStillExpands);
        Run("raw goal has no recipe", RawGoal);

        Console.WriteLine(failures == 0 ? "All planner tests passed." : $"{failures} test(s) failed.");
        return failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine($"FAIL  {name}: {ex.Message}");
        }
    }

    private static void StepOrder()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("B")));
        book.Add(Recipe("B", 1, 0, Item("C")));

        var plan = Planner.Build("A", false, book, Costs(("C", 1)));
        Equal("B", plan.Steps[0].ResultId, "first step");
        Equal("A", plan.Steps[1].ResultId, "second step");
    }

    private static void SharedRawMaterial()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0,
            Item("B"),
            Item("C", 2)));
        book.Add(Recipe("B", 1, 0, Item("D")));
        book.Add(Recipe("C", 1, 0, Item("D")));

        var plan = Planner.Build("A", false, book, Costs(("D", 1)));
        var d = Single(plan.Materials, "D");
        Equal(3, d.Amount, "D amount");
        Equal(3, plan.Steps.Count, "step count");
    }

    private static void RecipeYield()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("E", 3)));
        book.Add(Recipe("E", 2, 0, Item("F")));

        var plan = Planner.Build("A", false, book, Costs(("F", 1)));
        Equal(2, Single(plan.Steps, "E").Crafts, "E crafts");
        Equal(2, Single(plan.Materials, "F").Amount, "F amount");
    }

    private static void ReusableTool()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Quality("cutting", 1, false)));

        var plan = Planner.Build("A", false, book, Costs());
        Equal(0, plan.Materials.Count, "raw count");
        Equal(1, plan.Tools.Count, "tool count");
        Equal("cutting", plan.Tools[0].QualityId, "quality");
    }

    private static void ResolvedToolItem()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Quality("cutting", 1, false)));

        var plan = Planner.Build("A", false, book, Costs(),
            null, null, null, (quality, level) => "flimsyknife");

        Equal(1, plan.Tools.Count, "tool count");
        Equal("flimsyknife", plan.Tools[0].ItemId, "tool item");
        Equal(1, plan.Materials.Count, "material count");
        Equal("flimsyknife", plan.Materials[0].Id, "tool material");
        True(plan.Materials[0].IsTool, "tool material flag");
    }

    private static void ConsumedQualityProvider()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Quality("foliage", 1, true)));

        var plan = Planner.Build("A", false, book, Costs(("foliage", 0)),
            (quality, level) => quality == "foliage" ? "foliage" : null);

        Equal(1, Single(plan.Materials, "foliage").Amount, "foliage count");
        Equal("foliage", Single(plan.Materials, "foliage").QualityId, "quality tag");
        Equal(0, plan.Tools.Count, "tool count");
    }

    private static void ConsumedQualityExpands()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Quality("foliage", 1, true)));
        book.Add(Recipe("foliage", 1, 0, Item("funguschunk", 2)));

        var plan = Planner.Build("A", false, book, Costs(("funguschunk", 0)),
            (quality, level) => quality == "foliage" ? "foliage" : null);

        Equal(2, Single(plan.Materials, "funguschunk").Amount, "fungus count");
        Equal(1, Single(plan.Steps, "foliage").Crafts, "foliage crafts");
    }

    private static void StopAtFundamental()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("foliage", 2)));
        book.Add(Recipe("foliage", 1, 0, Item("funguschunk", 2)));

        var plan = Planner.Build("A", false, book, Costs(("foliage", 1)),
            null, id => id == "foliage");

        Equal(2, Single(plan.Materials, "foliage").Amount, "foliage count");
        Equal(0, plan.Materials.Count(m => m.Id == "funguschunk"), "fungus hidden");
        Equal(1, plan.Suppressed.Count, "source note count");
        Equal("foliage", plan.Suppressed[0].Id, "source note id");
        True(plan.Craftables.Any(c => c.Id == "foliage"), "source choice exists");
    }

    private static void AvailableIntermediate()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("B", 2)));
        book.Add(Recipe("B", 1, 0, Item("C")));

        var partial = Planner.Build("A", false, book, Costs(("C", 1)),
            null, null, (id, liquid, quality, level) => id == "B" ? 1 : 0);
        Equal(1, Single(partial.Steps, "B").Crafts, "B crafts");
        Equal(1, Single(partial.Materials, "C").Amount, "C amount");

        var full = Planner.Build("A", false, book, Costs(("C", 1)),
            null, null, (id, liquid, quality, level) => id == "B" ? 2 : 0);
        True(full.Steps.All(s => s.ResultId != "B"), "B step skipped");
        Equal(0, full.Materials.Count, "raw count");
    }

    private static void AvailableRaw()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("D", 3)));

        var plan = Planner.Build("A", false, book, Costs(("D", 1)),
            null, null, (id, liquid, quality, level) => id == "D" ? 1 : 0);
        Equal(3, Single(plan.Materials, "D").Amount, "D amount");
    }

    private static void LiquidGoal()
    {
        var book = new RecipeBook();
        book.Add(LiquidRecipe("soup", 40, Liquid("water", 40)));
        book.Add(Recipe("waterbottle", 1, 0, Item("stick")));

        var plan = Planner.Build("soup", true, book, Costs(("stick", 0)));
        Equal(1, Single(plan.Steps, "soup").Crafts, "soup crafts");
        Equal(40, Single(plan.Materials, "water").Amount, "water mL");
    }

    private static void ConditionFloor()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("D", 1, 0.5), Item("D", 1, 0.9)));

        var plan = Planner.Build("A", false, book, Costs(("D", 1)));
        Equal(2, Single(plan.Materials, "D").Amount, "D count");
        Equal(0.9, Single(plan.Materials, "D").MinCondition, "D condition");
    }

    private static void Cycle()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("B")));
        book.Add(Recipe("B", 1, 0, Item("A")));

        var plan = Planner.Build("A", false, book, Costs());
        True(plan.Warnings.Count > 0, "expected a warning");
    }

    private static void UnselectedCycleNoWarning()
    {
        var book = new RecipeBook();
        book.Add(Recipe("X", 1, 0, Item("ok")));
        book.Add(Recipe("X", 1, 0, Item("X")));

        var plan = Planner.Build("X", false, book, Costs(("ok", 1)));
        Single(plan.Materials, "ok");
        Equal(0, plan.Warnings.Count, "warning count");
    }

    private static void CheapestRecipe()
    {
        var book = new RecipeBook();
        book.Add(Recipe("X", 1, 0, Item("expensive")));
        book.Add(Recipe("X", 1, 0, Item("cheap")));

        var plan = Planner.Build("X", false, book, Costs(("expensive", 5), ("cheap", 1)));
        Equal(1, plan.Materials.Count, "material count");
        Equal("cheap", plan.Materials[0].Id, "chosen material");
    }

    private static void CraftedLiquidCost()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Liquid("broth", 100)));
        book.Add(Recipe("A", 1, 0, Item("rawexpensive")));
        book.Add(LiquidRecipe("broth", 100, Item("brothraw")));

        var plan = Planner.Build("A", false, book, Costs(("brothraw", 10), ("rawexpensive", 5)));
        Single(plan.Materials, "rawexpensive");
        True(plan.Materials.All(m => m.Id != "brothraw"), "chose the cheap raw route");
    }

    private static void UnequalYieldBatch()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Liquid("L", 100)));
        book.Add(LiquidRecipe("L", 10, Item("cheap")));
        book.Add(LiquidRecipe("L", 100, Item("pricey")));

        var plan = Planner.Build("A", false, book, Costs(("cheap", 2), ("pricey", 10)));
        Equal(1, Single(plan.Steps, "L").Crafts, "L crafts");
        Single(plan.Materials, "pricey");
    }

    private static void SpecificTool()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Tool("knife", 0.5), Tool("knife", 0.9)));

        var plan = Planner.Build("A", false, book, Costs());
        Equal(0, plan.Materials.Count, "material count");
        Equal(1, plan.Tools.Count, "tool count");
        Equal("knife", plan.Tools[0].ItemId, "tool item");
        Equal(0.9, plan.Tools[0].MinCondition, "tool condition");
    }

    private static void QualityTool()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Quality("cutting", 1, false), Quality("cutting", 3, false)));

        var plan = Planner.Build("A", false, book, Costs());
        Equal(1, plan.Tools.Count, "tool count");
        Equal(3, plan.Tools[0].Level, "quality level");
    }

    private static void SharedIntermediateYield()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("B", 3)));
        book.Add(Recipe("B", 2, 0, Item("C")));

        var plan = Planner.Build("A", false, book, Costs(("C", 1)));
        Equal(2, Single(plan.Steps, "B").Crafts, "B crafts");
        Equal(2, Single(plan.Materials, "C").Amount, "C amount");
    }

    private static void CostTableStillExpands()
    {
        var book = new RecipeBook();
        book.Add(Recipe("A", 1, 0, Item("D")));

        var plan = Planner.Build("A", false, book, Costs(("A", 0), ("D", 1)));
        Equal(1, Single(plan.Steps, "A").Crafts, "A crafts");
        Single(plan.Materials, "D");
    }

    private static void RawGoal()
    {
        var book = new RecipeBook();

        var plan = Planner.Build("loose", false, book, Costs(("loose", 0)));
        Equal(1, plan.Materials.Count, "material count");
        Equal("loose", plan.Materials[0].Id, "material");
    }

    private static RecipeDef Recipe(string id, double yield, int intRequirement, params IngredientDef[] ingredients)
    {
        var recipe = new RecipeDef
        {
            ResultId = id,
            Yield = yield,
            IntRequirement = intRequirement
        };
        recipe.Ingredients.AddRange(ingredients);
        return recipe;
    }

    private static RecipeDef LiquidRecipe(string id, double ml, params IngredientDef[] ingredients)
    {
        var recipe = Recipe(id, ml, 0, ingredients);
        recipe.ResultIsLiquid = true;
        return recipe;
    }

    private static IngredientDef Item(string id, double amount = 1, double condition = 0)
    {
        return new IngredientDef { ItemId = id, Amount = amount, MinCondition = condition };
    }

    private static IngredientDef Liquid(string id, double ml)
    {
        return new IngredientDef { ItemId = id, Amount = ml, IsLiquid = true };
    }

    private static IngredientDef Quality(string id, double level, bool consumed)
    {
        return new IngredientDef { QualityId = id, Amount = level, Consumed = consumed };
    }

    private static IngredientDef Tool(string id, double condition)
    {
        return new IngredientDef { ItemId = id, Consumed = false, MinCondition = condition };
    }

    private static CostTable Costs(params (string Id, int Tier)[] entries)
    {
        var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries) dict[entry.Id] = entry.Tier;
        return new CostTable(dict);
    }

    private static MaterialNeed Single(IEnumerable<MaterialNeed> materials, string id)
    {
        var matches = materials.Where(m => m.Id == id).ToList();
        True(matches.Count == 1, $"expected one material '{id}', got {matches.Count}");
        return matches[0];
    }

    private static PlanStep Single(IEnumerable<PlanStep> steps, string id)
    {
        var matches = steps.Where(s => s.ResultId == id).ToList();
        True(matches.Count == 1, $"expected one step '{id}', got {matches.Count}");
        return matches[0];
    }

    private static void Equal(double expected, double actual, string what)
    {
        if (Math.Abs(expected - actual) > 1e-6)
            throw new Exception($"{what}: expected {expected}, got {actual}");
    }

    private static void Equal(string expected, string actual, string what)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new Exception($"{what}: expected '{expected}', got '{actual}'");
    }

    private static void True(bool value, string what)
    {
        if (!value) throw new Exception(what);
    }
}

using System;
using System.Collections.Generic;

namespace ScavCraftatype.Core
{
    public sealed class IngredientDef
    {
        public string ItemId;
        public string QualityId;

        public double Amount = 1;
        public double MinCondition;
        public bool IsLiquid;
        public bool Consumed = true;

        public bool IsQuality => !string.IsNullOrEmpty(QualityId);
    }

    public sealed class RecipeDef
    {
        public string Key;
        public string ResultId;
        public bool ResultIsLiquid;
        public double Yield = 1;
        public int IntRequirement;
        public readonly List<IngredientDef> Ingredients = new List<IngredientDef>();
    }

    public sealed class RecipeBook
    {
        private readonly Dictionary<string, List<RecipeDef>> byResult =
            new Dictionary<string, List<RecipeDef>>(StringComparer.OrdinalIgnoreCase);

        public static string KeyFor(string id, bool isLiquid)
        {
            return (isLiquid ? "L:" : "I:") + (id ?? string.Empty);
        }

        public void Add(RecipeDef recipe)
        {
            if (recipe == null || string.IsNullOrEmpty(recipe.ResultId)) return;

            var key = KeyFor(recipe.ResultId, recipe.ResultIsLiquid);
            if (!byResult.TryGetValue(key, out var list))
            {
                list = new List<RecipeDef>();
                byResult[key] = list;
            }

            list.Add(recipe);
        }

        public IReadOnlyList<RecipeDef> For(string id, bool isLiquid)
        {
            return byResult.TryGetValue(KeyFor(id, isLiquid), out var list)
                ? list
                : (IReadOnlyList<RecipeDef>)Array.Empty<RecipeDef>();
        }

        public IEnumerable<string> ResultKeys => byResult.Keys;
    }

    public sealed class CostTable
    {
        private readonly Dictionary<string, int> tiers;

        public CostTable(IDictionary<string, int> rawTiers = null)
        {
            tiers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (rawTiers == null) return;

            foreach (var pair in rawTiers)
                if (!string.IsNullOrEmpty(pair.Key)) tiers[pair.Key] = pair.Value;
        }

        public static CostTable Empty => new CostTable();

        public int For(string id)
        {
            return !string.IsNullOrEmpty(id) && tiers.TryGetValue(id, out var tier) ? tier : 2;
        }

        public bool IsListed(string id)
        {
            return !string.IsNullOrEmpty(id) && tiers.ContainsKey(id);
        }
    }

    public sealed class MaterialNeed
    {
        public string Id;
        public bool IsLiquid;
        public double Amount;
        public double MinCondition;

        public string QualityId;
        public double QualityLevel;
        public bool IsTool;
    }

    public sealed class QualityNeed
    {
        public string QualityId;
        public double Level;
        public bool IsTool;

        public string ItemId;

        public double MinCondition;
    }

    public sealed class SuppressedSource
    {
        public string Id;
        public RecipeDef Recipe;
    }

    public sealed class CraftableSource
    {
        public string Id;
        public bool IsLiquid;
        public readonly List<RecipeDef> Recipes = new List<RecipeDef>();
    }

    public sealed class PlanStep
    {
        public string ResultId;
        public bool IsLiquid;
        public int Crafts;
        public int IntRequirement;
        public RecipeDef Recipe;
    }

    public sealed class Plan
    {
        public string GoalId;
        public bool GoalIsLiquid;
        public readonly List<MaterialNeed> Materials = new List<MaterialNeed>();
        public readonly List<QualityNeed> Tools = new List<QualityNeed>();
        public readonly List<PlanStep> Steps = new List<PlanStep>();
        public readonly List<SuppressedSource> Suppressed = new List<SuppressedSource>();
        public readonly List<CraftableSource> Craftables = new List<CraftableSource>();
        public readonly List<string> Warnings = new List<string>();
    }
}

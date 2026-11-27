using System;
using System.Collections.Generic;

namespace ScavCraftatype.Core
{
    public static class Planner
    {
        public static Plan Build(string goalId, bool goalIsLiquid, RecipeBook book, CostTable costs,
            Func<string, double, string> qualityResolver = null,
            Func<string, bool> stopAt = null,
            Func<string, bool, string, double, double> available = null,
            Func<string, double, string> toolResolver = null)
        {
            var plan = new Plan { GoalId = goalId, GoalIsLiquid = goalIsLiquid };
            if (book == null || costs == null || string.IsNullOrWhiteSpace(goalId))
            {
                plan.Warnings.Add("No goal selected.");
                return plan;
            }

            var chooser = new RecipeChooser(book, costs, qualityResolver, stopAt);

            var order = new List<Node>();
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Visit(goalId, goalIsLiquid, book, order, state, qualityResolver, stopAt, toolResolver);

            var orderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < order.Count; i++) orderIndex[order[i].Key] = i;

            var demand = new Dictionary<string, Demand>(StringComparer.OrdinalIgnoreCase);
            var toolDemands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddDemand(demand, goalId, goalIsLiquid, 1, 0);

            for (var i = order.Count - 1; i >= 0; i--)
            {
                var node = order[i];
                if (!demand.TryGetValue(node.Key, out var need) || need.Amount <= 0) continue;

                if (stopAt != null && stopAt(node.Id))
                {
                    var hidden = chooser.ChooseForAmount(node.Id, node.IsLiquid, need.Amount);
                    if (hidden != null)
                        plan.Suppressed.Add(new SuppressedSource { Id = node.Id, Recipe = hidden });
                    continue;
                }

                var have = available == null
                    ? 0
                    : available(node.Id, node.IsLiquid, need.QualityId, need.QualityLevel);
                var remaining = need.Amount - have;
                if (remaining <= 1e-6) continue;

                var recipe = chooser.ChooseForAmount(node.Id, node.IsLiquid, remaining);
                if (recipe == null) continue;

                var yield = recipe.Yield;
                if (yield <= 0)
                {
                    plan.Warnings.Add($"Recipe for '{recipe.ResultId}' has no yield; treated as 1.");
                    yield = 1;
                }

                var crafts = Math.Max(1, (int)Math.Ceiling(remaining / yield - 1e-9));
                plan.Steps.Add(new PlanStep
                {
                    ResultId = recipe.ResultId,
                    IsLiquid = recipe.ResultIsLiquid,
                    Crafts = crafts,
                    IntRequirement = recipe.IntRequirement,
                    Recipe = recipe
                });

                foreach (var ingredient in recipe.Ingredients)
                {
                    if (ingredient == null) continue;

                    if (ingredient.IsQuality)
                    {
                        if (!ingredient.Consumed)
                        {
                            var tool = toolResolver?.Invoke(ingredient.QualityId, ingredient.Amount);
                            AddQualityNeed(plan, ingredient, tool);
                            if (!string.IsNullOrWhiteSpace(tool) && toolDemands.Add(tool))
                            {
                                AddDemand(demand, tool, false, 1, ingredient.MinCondition,
                                    ingredient.QualityId, ingredient.Amount, true);
                            }
                            continue;
                        }

                        var provider = qualityResolver?.Invoke(ingredient.QualityId, ingredient.Amount);
                        if (string.IsNullOrWhiteSpace(provider))
                        {
                            AddQualityNeed(plan, ingredient, null);
                            continue;
                        }

                        var providerKey = RecipeBook.KeyFor(provider, false);
                        if (providerKey.Equals(node.Key, StringComparison.OrdinalIgnoreCase) ||
                            (orderIndex.TryGetValue(providerKey, out var providerIndex) && providerIndex >= i))
                        {
                            plan.Warnings.Add($"Cycle: '{recipe.ResultId}' depends on '{provider}'.");
                            continue;
                        }

                        AddDemand(demand, provider, false, crafts, ingredient.MinCondition,
                            ingredient.QualityId, ingredient.Amount);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(ingredient.ItemId))
                    {
                        plan.Warnings.Add($"Recipe for '{recipe.ResultId}' has an ingredient with no item id.");
                        continue;
                    }

                    if (!ingredient.Consumed)
                    {
                        AddSpecificToolNeed(plan, ingredient);
                        continue;
                    }

                    var childKey = RecipeBook.KeyFor(ingredient.ItemId, ingredient.IsLiquid);
                    if (childKey.Equals(node.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        plan.Warnings.Add($"Cycle: '{recipe.ResultId}' needs itself.");
                        continue;
                    }

                    if (orderIndex.TryGetValue(childKey, out var childIndex) && childIndex >= i)
                    {
                        plan.Warnings.Add($"Cycle: '{recipe.ResultId}' depends on '{ingredient.ItemId}'.");
                        continue;
                    }

                    AddDemand(demand, ingredient.ItemId, ingredient.IsLiquid,
                        ingredient.Amount * crafts,
                        ingredient.IsLiquid ? 0 : ingredient.MinCondition);
                }
            }

            // Demand propagation walks parents first; crafting must walk ingredients first.
            plan.Steps.Reverse();

            foreach (var pair in demand)
            {
                var need = pair.Value;
                if (need.Amount <= 0) continue;

                var recipes = book.For(need.Id, need.IsLiquid);
                if (recipes.Count > 0)
                {
                    var craftable = new CraftableSource
                    {
                        Id = need.Id,
                        IsLiquid = need.IsLiquid
                    };
                    craftable.Recipes.AddRange(recipes);
                    plan.Craftables.Add(craftable);
                }

                if (recipes.Count > 0 && (stopAt == null || !stopAt(need.Id)))
                    continue;

                plan.Materials.Add(new MaterialNeed
                {
                    Id = need.Id,
                    IsLiquid = need.IsLiquid,
                    Amount = need.IsLiquid ? need.Amount : Math.Ceiling(need.Amount - 1e-9),
                    MinCondition = need.IsLiquid ? 0 : need.MinCondition,
                    QualityId = need.QualityId,
                    QualityLevel = need.QualityLevel,
                    IsTool = need.IsTool
                });
            }

            return plan;
        }

        private static void Visit(string id, bool isLiquid, RecipeBook book, List<Node> order,
            Dictionary<string, int> state, Func<string, double, string> qualityResolver,
            Func<string, bool> stopAt, Func<string, double, string> toolResolver)
        {
            var key = RecipeBook.KeyFor(id, isLiquid);
            if (state.TryGetValue(key, out var status) && (status == 1 || status == 2)) return;

            state[key] = 1;
            if (stopAt != null && stopAt(id))
            {
                state[key] = 2;
                order.Add(new Node(key, id, isLiquid));
                return;
            }

            // Traverse every candidate recipe. The actual pick depends on demand,
            // so the order must contain children of alternatives too.
            foreach (var recipe in book.For(id, isLiquid))
            {
                foreach (var ingredient in recipe.Ingredients)
                {
                    if (ingredient == null) continue;

                    if (ingredient.IsQuality)
                    {
                        var provider = ingredient.Consumed
                            ? qualityResolver?.Invoke(ingredient.QualityId, ingredient.Amount)
                            : toolResolver?.Invoke(ingredient.QualityId, ingredient.Amount);

                        if (!string.IsNullOrWhiteSpace(provider))
                            Visit(provider, false, book, order, state, qualityResolver, stopAt, toolResolver);
                        continue;
                    }

                    if (!ingredient.Consumed || string.IsNullOrWhiteSpace(ingredient.ItemId)) continue;
                    Visit(ingredient.ItemId, ingredient.IsLiquid, book, order, state, qualityResolver, stopAt,
                        toolResolver);
                }
            }

            state[key] = 2;
            order.Add(new Node(key, id, isLiquid));
        }

        private static void AddDemand(Dictionary<string, Demand> demand, string id, bool isLiquid,
            double amount, double minCondition, string qualityId = null, double qualityLevel = 0,
            bool isTool = false)
        {
            var key = RecipeBook.KeyFor(id, isLiquid);
            if (!demand.TryGetValue(key, out var need))
            {
                need = new Demand { Id = id, IsLiquid = isLiquid };
                demand[key] = need;
            }

            need.Amount += amount;
            if (!isLiquid && minCondition > need.MinCondition) need.MinCondition = minCondition;
            if (!string.IsNullOrEmpty(qualityId))
            {
                need.QualityId = qualityId;
                if (qualityLevel > need.QualityLevel) need.QualityLevel = qualityLevel;
            }
            if (isTool) need.IsTool = true;
        }

        private static void AddQualityNeed(Plan plan, IngredientDef ingredient, string itemId)
        {
            var name = ingredient.QualityId;
            if (ingredient.Consumed)
                plan.Warnings.Add($"Quality ingredient '{name}' is consumed; its raw item count is omitted.");

            foreach (var existing in plan.Tools)
            {
                if (!existing.IsTool || existing.QualityId != name) continue;
                var level = QualityLevel(ingredient);
                if (level > existing.Level) existing.Level = level;
                if (string.IsNullOrEmpty(existing.ItemId) && !string.IsNullOrEmpty(itemId))
                    existing.ItemId = itemId;
                return;
            }

            plan.Tools.Add(new QualityNeed
            {
                QualityId = name,
                Level = ingredient.Amount,
                IsTool = true,
                ItemId = itemId
            });
        }

        private static void AddSpecificToolNeed(Plan plan, IngredientDef ingredient)
        {
            foreach (var existing in plan.Tools)
            {
                if (!existing.IsTool || existing.ItemId != ingredient.ItemId) continue;
                if (ingredient.MinCondition > existing.MinCondition) existing.MinCondition = ingredient.MinCondition;
                return;
            }

            plan.Tools.Add(new QualityNeed
            {
                ItemId = ingredient.ItemId,
                IsTool = true,
                MinCondition = ingredient.MinCondition,
                Level = 1
            });
        }

        private static double QualityLevel(IngredientDef ingredient)
        {
            return ingredient.Amount <= 0 ? 1 : ingredient.Amount;
        }

        private sealed class Demand
        {
            public string Id;
            public bool IsLiquid;
            public double Amount;
            public double MinCondition;
            public string QualityId;
            public double QualityLevel;
            public bool IsTool;
        }

        private sealed class Node
        {
            public Node(string key, string id, bool isLiquid)
            {
                Key = key;
                Id = id;
                IsLiquid = isLiquid;
            }

            public string Key;
            public string Id;
            public bool IsLiquid;
        }

        private sealed class RecipeChooser
        {
            private readonly RecipeBook book;
            private readonly CostTable costs;
            private readonly Func<string, double, string> qualityResolver;
            private readonly Func<string, bool> stopAt;

            private readonly Dictionary<string, double> unitCosts =
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> scoring = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public RecipeChooser(RecipeBook book, CostTable costs,
                Func<string, double, string> qualityResolver, Func<string, bool> stopAt)
            {
                this.book = book;
                this.costs = costs;
                this.qualityResolver = qualityResolver;
                this.stopAt = stopAt;
            }

            public RecipeDef ChooseForAmount(string id, bool isLiquid, double amount)
            {
                var list = book.For(id, isLiquid);
                if (list.Count == 0) return null;

                var key = RecipeBook.KeyFor(id, isLiquid);
                RecipeDef best = null;
                var bestCost = double.MaxValue;
                var bestCrafts = int.MaxValue;

                foreach (var recipe in list)
                {
                    var yield = recipe.Yield <= 0 ? 1 : recipe.Yield;
                    var crafts = Math.Max(1, (int)Math.Ceiling(amount / yield - 1e-9));
                    var cost = RecipeScore(recipe, key) * crafts;

                    if (cost > bestCost + 1e-9) continue;
                    if (Math.Abs(cost - bestCost) <= 1e-9 && crafts >= bestCrafts) continue;

                    best = recipe;
                    bestCost = cost;
                    bestCrafts = crafts;
                }

                return best;
            }

            public double UnitCost(string id, bool isLiquid)
            {
                var key = RecipeBook.KeyFor(id, isLiquid);
                if (unitCosts.TryGetValue(key, out var cached)) return cached;

                if (stopAt != null && stopAt(id))
                {
                    var raw = costs.For(id);
                    unitCosts[key] = raw;
                    return raw;
                }

                if (costs.IsListed(id))
                {
                    var raw = costs.For(id);
                    unitCosts[key] = raw;
                    return raw;
                }

                if (!scoring.Add(key)) return 20;

                var list = book.For(id, isLiquid);
                if (list.Count == 0)
                {
                    var raw = costs.For(id);
                    unitCosts[key] = raw;
                    scoring.Remove(key);
                    return raw;
                }

                var best = double.MaxValue;
                foreach (var recipe in list)
                {
                    var score = RecipeScore(recipe, key);
                    var yield = recipe.Yield <= 0 ? 1 : recipe.Yield;
                    // Liquid costs are quoted per 100 mL everywhere else.
                    var unit = Math.Max(0, score) / yield * (isLiquid ? 100.0 : 1.0);
                    if (unit < best) best = unit;
                }

                scoring.Remove(key);
                if (best == double.MaxValue) best = costs.For(id);
                unitCosts[key] = best;
                return best;
            }

            private double RecipeScore(RecipeDef recipe, string ownerKey)
            {
                var score = 0.5 + Math.Max(0, recipe.IntRequirement) * 0.05;
                foreach (var ingredient in recipe.Ingredients)
                {
                    if (ingredient == null) continue;

                    if (ingredient.IsQuality)
                    {
                        if (!ingredient.Consumed)
                        {
                            score += 0.8;
                            continue;
                        }

                        var provider = qualityResolver?.Invoke(ingredient.QualityId, ingredient.Amount);
                        score += string.IsNullOrWhiteSpace(provider) ? 2 : UnitCost(provider, false);
                        continue;
                    }

                    if (!ingredient.Consumed)
                    {
                        score += 1.0;
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(ingredient.ItemId))
                    {
                        score += 2;
                        continue;
                    }

                    var childKey = RecipeBook.KeyFor(ingredient.ItemId, ingredient.IsLiquid);
                    if (childKey.Equals(ownerKey, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 20;
                        continue;
                    }

                    var unit = UnitCost(ingredient.ItemId, ingredient.IsLiquid);
                    score += ingredient.IsLiquid
                        ? unit * (ingredient.Amount / 100.0)
                        : unit * ingredient.Amount;
                }

                return score;
            }
        }
    }
}

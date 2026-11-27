using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using CUCoreLib.Helpers;
using CUCoreLib.Registries;
using ScavCraftatype.Core;
using Newtonsoft.Json;
using UnityEngine;

namespace ScavCraftatype
{
    internal sealed class CraftGoal
    {
        public string Id;
        public bool IsLiquid;
        public string Name;
    }

    internal static class GameRecipes
    {
        public static RecipeBook BuildBook()
        {
            var book = new RecipeBook();
            var recipes = Recipes.GetVisibleRecipes();
            if (recipes == null) return book;

            foreach (var recipe in recipes)
            {
                if (recipe?.result == null || string.IsNullOrWhiteSpace(recipe.result.id)) continue;
                // Repair recipes consume the item they "produce"; they are not a from-scratch source.
                if (recipe.isRepair) continue;

                var def = new RecipeDef
                {
                    Key = recipe.index.ToString(),
                    ResultId = recipe.result.id.Trim(),
                    ResultIsLiquid = recipe.result.isLiquid,
                    Yield = recipe.result.isLiquid
                        ? Math.Max(0.01, recipe.result.resultCondition)
                        : Math.Max(1, recipe.result.amount),
                    IntRequirement = recipe.INT
                };

                if (recipe.items != null)
                {
                    foreach (var item in recipe.items)
                    {
                        if (item == null) continue;

                        var ingredient = new IngredientDef
                        {
                            IsLiquid = item.isLiquid,
                            Consumed = item.destroyItem,
                            MinCondition = item.minimumCondition
                        };

                        if (item.quality != null)
                        {
                            ingredient.QualityId = item.quality.id;
                            ingredient.Amount = item.quality.amount <= 0 ? 1 : item.quality.amount;
                        }
                        else
                        {
                            ingredient.ItemId = item.specificId;
                            ingredient.Amount = item.isLiquid ? item.minimumCondition : 1;
                        }

                        def.Ingredients.Add(ingredient);
                    }
                }

                book.Add(def);
            }

            return book;
        }

        public static List<CraftGoal> BuildGoals(RecipeBook book)
        {
            var goals = new Dictionary<string, CraftGoal>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in book.ResultKeys)
            {
                var isLiquid = key.StartsWith("L:", StringComparison.Ordinal);
                var id = key.Substring(2);
                if (string.IsNullOrWhiteSpace(id)) continue;

                goals[key] = new CraftGoal
                {
                    Id = id,
                    IsLiquid = isLiquid,
                    Name = DisplayName(id, isLiquid)
                };
            }

            return goals.Values
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static Func<string, double, string> BuildQualityResolver(RecipeBook book, CostTable costs)
        {
            var providers = new Dictionary<string, List<Provider>>(StringComparer.OrdinalIgnoreCase);

            if (Item.GlobalItems != null)
            {
                foreach (var entry in Item.GlobalItems)
                {
                    var info = entry.Value;
                    if (info?.qualities == null) continue;

                    foreach (var quality in info.qualities)
                    {
                        if (quality == null || string.IsNullOrWhiteSpace(quality.id)) continue;

                        if (!providers.TryGetValue(quality.id, out var list))
                        {
                            list = new List<Provider>();
                            providers[quality.id] = list;
                        }

                        list.Add(new Provider(entry.Key, quality.amount <= 0 ? 1 : quality.amount));
                    }
                }
            }

            return (qualityId, level) =>
            {
                if (string.IsNullOrWhiteSpace(qualityId) ||
                    !providers.TryGetValue(qualityId, out var list) || list.Count == 0)
                    return null;

                Provider best = null;
                var bestScore = double.MaxValue;
                foreach (var provider in list)
                {
                    if (provider.Level + 1e-6 < level) continue;

                    var score = provider.Id.Equals(qualityId, StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : book.For(provider.Id, false).Count == 0
                            ? 1 + costs.For(provider.Id)
                            : 2;

                    if (score >= bestScore) continue;
                    best = provider;
                    bestScore = score;
                }

                return best?.Id;
            };
        }

        private sealed class Provider
        {
            public Provider(string id, double level)
            {
                Id = id;
                Level = level;
            }

            public string Id;
            public double Level;
        }

        private static readonly Dictionary<string, string> PreferredTools =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["cutting"] = "flimsyknife",
                ["hammering"] = "makeshiftdiggingtool",
                ["nails"] = "nails",
                ["firestarter"] = "firestarter",
                ["heatsource"] = "campfire"
            };

        public static Func<string, double, string> BuildToolResolver(RecipeBook book, CostTable costs)
        {
            var fallback = BuildQualityResolver(book, costs);

            return (quality, level) =>
            {
                // A stick is the cheapest level-1 hammer; higher hammering needs a real tool.
                if (quality.Equals("hammering", StringComparison.OrdinalIgnoreCase) &&
                    level <= 1 && HasQuality("stick", quality, level))
                    return "stick";

                if (PreferredTools.TryGetValue(quality, out var preferred) &&
                    HasQuality(preferred, quality, level))
                    return preferred;

                return fallback(quality, level);
            };
        }

        private static bool HasQuality(string itemId, string qualityId, double level)
        {
            if (Item.GlobalItems == null ||
                !Item.GlobalItems.TryGetValue(itemId, out var info) ||
                info.qualities == null)
                return false;

            foreach (var quality in info.qualities)
            {
                if (quality == null || !quality.id.Equals(qualityId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (quality.amount + 1e-6 >= level) return true;
            }

            return false;
        }

        public static List<Item> GetAvailableItems()
        {
            var items = new List<Item>();
            var seen = new HashSet<int>();
            if (!CUCoreUtils.TryGetBody(out var body) || body == null) return items;

            foreach (var item in body.GetAllItemsThorough())
                AddItemTree(item, items, seen);

            var hits = Physics2D.OverlapCircleAll(body.transform.position, 10f, LayerMask.GetMask("Item"));
            foreach (var hit in hits)
                if (hit != null && hit.TryGetComponent(out Item item) && body.DoPickupCheck(item, true))
                    AddItemTree(item, items, seen);

            return items;
        }

        private static void AddItemTree(Item item, List<Item> items, HashSet<int> seen)
        {
            if (item == null || !seen.Add(item.GetInstanceID())) return;
            items.Add(item);

            if (!item.GetComponent<Container>()) return;
            foreach (Transform child in item.transform)
                if (child.TryGetComponent(out Item nested))
                    AddItemTree(nested, items, seen);
        }

        public static Func<string, bool, string, double, double> BuildAvailability(List<Item> items)
        {
            return (id, isLiquid, qualityId, qualityLevel) =>
            {
                double count = 0;
                foreach (var item in items)
                {
                    if (item.condition <= 0) continue;

                    if (isLiquid)
                    {
                        var container = item.GetComponent<WaterContainerItem>();
                        if (container != null) count += container.AmountOf(id);
                    }
                    else if (!string.IsNullOrEmpty(qualityId)
                                 ? HasQuality(item, qualityId, qualityLevel)
                                 : item.id == id)
                    {
                        count += 1;
                    }
                }

                return count;
            };
        }

        private static bool HasQuality(Item item, string qualityId, double level)
        {
            var stats = item.Stats;
            if (stats?.qualities == null) return false;

            foreach (var quality in stats.qualities)
            {
                if (quality == null || !quality.id.Equals(qualityId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (quality.amount + 1e-6 >= level) return true;
            }

            return false;
        }

        public static Sprite GetIcon(string id, bool isLiquid, out Color color)
        {
            color = Color.white;

            if (isLiquid)
            {
                if (Liquids.Registry != null && Liquids.Registry.TryGetValue(id, out var liquid))
                    color = liquid.color;
                return Resources.Load<Sprite>("Sprites/droplet");
            }

            var prefab = Resources.Load<GameObject>(id);
            var renderer = prefab == null ? null : prefab.GetComponent<SpriteRenderer>();
            return renderer == null ? null : renderer.sprite;
        }

        public static string DisplayName(string id, bool isLiquid)
        {
            if (string.IsNullOrEmpty(id)) return "?";

            var category = isLiquid ? "liquid" : "item";
            // Three args: category, key, empty fallback. A two-arg call is (key, fallback).
            var name = LocaleRegistry.Get(category, id, string.Empty);
            if (!string.IsNullOrWhiteSpace(name) && !name.Equals(id, StringComparison.OrdinalIgnoreCase))
                return name;

            if (!isLiquid && Item.GlobalItems != null &&
                Item.GlobalItems.TryGetValue(id, out var info) &&
                !string.IsNullOrWhiteSpace(info.fullName))
                return info.fullName;

            return id;
        }

        public static CostTable LoadCosts(BaseUnityPlugin plugin)
        {
            var defaults = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                // 0 = lying around, 5 = deep-layer / trader / boss-gated
                ["stick"] = 0,
                ["foliage"] = 0,
                ["woodcube"] = 0,
                ["funguschunk"] = 0,
                ["stonefruitopen"] = 1,
                ["plasticchunk"] = 1,
                ["rope"] = 1,
                ["string"] = 1,
                ["canvas"] = 1,
                ["scrapmetal"] = 1,
                ["scrappanel"] = 1,
                ["scraptube"] = 1,
                ["biochem"] = 1,
                ["rawcopper"] = 3,
                ["circuitboard"] = 3,
                ["titaniumsheet"] = 4,
                ["oxygencrystalshard"] = 4
            };

            try
            {
                var folder = plugin == null ? null : Path.GetDirectoryName(plugin.Info.Location);
                var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, "costs.json");
                if (path != null && File.Exists(path))
                {
                    var loaded = JsonConvert.DeserializeObject<Dictionary<string, int>>(File.ReadAllText(path));
                    if (loaded != null)
                        foreach (var pair in loaded)
                            defaults[pair.Key] = pair.Value;
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"Could not read costs.json: {ex.Message}");
            }

            return new CostTable(defaults);
        }
    }
}

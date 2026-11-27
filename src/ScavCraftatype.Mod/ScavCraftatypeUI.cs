using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx;
using CUCoreLib.Helpers;
using UnityEngine;
using UnityEngine.UI;
using ScavCraftatype.Core;

namespace ScavCraftatype
{
    internal sealed class ScavCraftatypeUI
    {
        private readonly BaseUnityPlugin plugin;
        private CUCoreUIScreen screen;
        private RecipeBook book;
        private CostTable costs;
        private Func<string, double, string> qualityResolver;
        private Func<string, double, string> toolResolver;
        private readonly Dictionary<string, bool> rawChoices =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private List<CraftGoal> goals = new List<CraftGoal>();
        private string search = string.Empty;
        private CraftGoal selected;
        private CUCoreUIScreen confirmScreen;
        private Action pendingCraft;

        public ScavCraftatypeUI(BaseUnityPlugin plugin)
        {
            this.plugin = plugin;

            CUCoreUtils.OnItemPickup += _ => RefreshSelected();
            CUCoreUtils.OnItemDrop += _ => RefreshSelected();
            CUCoreUtils.OnCrafted += (recipe, items) => RefreshSelected();
        }

        private void RefreshSelected()
        {
            if (IsOpen && selected != null) Select(selected);
        }

        public bool IsOpen => screen != null && screen.IsOpen;

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            Open(null, false);
        }

        public void OpenFocused(string focusId, bool focusLiquid)
        {
            Open(focusId, focusLiquid);
        }

        public void ToggleFocused(string focusId, bool focusLiquid)
        {
            if (IsOpen)
            {
                Close();
                return;
            }

            Open(focusId, focusLiquid);
        }

        private void Open(string focusId, bool focusLiquid)
        {
            if (IsOpen) return;
            if (!CUCoreUtils.IsInWorld())
            {
                Plugin.Logger?.LogInfo("Scav Craftatype: not in a world.");
                CUCoreUtils.ShowAlert("Start a run first.");
                return;
            }

            book = GameRecipes.BuildBook();
            Plugin.Logger?.LogInfo($"Scav Craftatype: recipe result count {book.ResultKeys.Count()}.");
            if (book.ResultKeys.Count() == 0)
            {
                CUCoreUtils.ShowAlert("No recipes loaded yet.");
                return;
            }

            costs = GameRecipes.LoadCosts(plugin);
            qualityResolver = GameRecipes.BuildQualityResolver(book, costs);
            toolResolver = GameRecipes.BuildToolResolver(book, costs);
            goals = GameRecipes.BuildGoals(book);

            selected = null;
            if (!string.IsNullOrEmpty(focusId))
                selected = goals.FirstOrDefault(g =>
                    g.Id.Equals(focusId, StringComparison.OrdinalIgnoreCase) &&
                    g.IsLiquid == focusLiquid);

            var json = CUCoreUI.LoadEmbedded("UI/scavcraftatype.cclui.json");
            Plugin.Logger?.LogInfo($"Scav Craftatype: layout length {json?.Length ?? 0}.");
            if (string.IsNullOrEmpty(json))
            {
                Plugin.Logger?.LogError("Could not load UI/scavcraftatype.cclui.json.");
                return;
            }

            screen = CUCoreUI.Open(json, this);
            Plugin.Logger?.LogInfo($"Scav Craftatype: screen built = {screen != null}.");
            if (screen == null)
            {
                Plugin.Logger?.LogError("Could not build the Scav Craftatype UI.");
                return;
            }

            screen.Closed += () => screen = null;
            search = string.Empty;
            RefreshList();
        }

        public void Close()
        {
            screen?.Close();
            screen = null;
        }

        // UI callbacks (resolved by CUCoreUI reflection)
        private void OnCloseClicked()
        {
            Close();
        }

        private void OnSearchChanged(string value)
        {
            search = value ?? string.Empty;
            RefreshList();
        }

        private void OnRecipeRowClicked(CUCoreUIItem row)
        {
            if (row?.Tag is CraftGoal goal) Select(goal);
        }

        private void OnCraftEverythingClicked()
        {
            if (selected == null || screen == null) return;

            var available = GameRecipes.GetAvailableItems();
            var plan = Planner.Build(selected.Id, selected.IsLiquid, book, costs,
                qualityResolver, null, GameRecipes.BuildAvailability(available), toolResolver);

            if (plan.Steps.Count == 0)
            {
                CUCoreUtils.ShowAlert("Nothing to craft.");
                return;
            }

            var missing = new List<string>();
            foreach (var material in plan.Materials)
            {
                var have = CountAvailable(material.Id, material.IsLiquid, material.MinCondition, available,
                    material.QualityId, material.QualityLevel);
                if (have + 1e-4 >= material.Amount) continue;

                missing.Add($"{GameRecipes.DisplayName(material.Id, material.IsLiquid)} " +
                            $"({FormatAmount(have)}/{FormatAmount(material.Amount)})");
            }

            if (missing.Count > 0)
            {
                Plugin.Logger?.LogInfo("Craft everything missing: " + string.Join("; ", missing));
                CUCoreUtils.ShowAlert("Missing: " + string.Join(", ", missing.Take(4)));
                return;
            }

            var jobs = new List<CraftJob>();
            foreach (var step in plan.Steps)
            {
                var recipe = FindRecipe(step);
                if (recipe == null)
                {
                    CUCoreUtils.ShowAlert("Could not resolve a recipe; stopped.");
                    return;
                }

                jobs.Add(new CraftJob { Recipe = recipe, Crafts = step.Crafts });
            }

            var body = PlayerCamera.main == null ? null : PlayerCamera.main.body;
            var risky = body == null
                ? new List<CraftJob>()
                : jobs.Where(j => j.Recipe.INT > body.skills.INT).ToList();

            if (risky.Count == 0)
            {
                BeginCraft(jobs);
                return;
            }

            var message = "These crafts are above your INT and can fail:\n" +
                          string.Join("\n", risky.Select(j =>
                              $"- {j.Recipe.fullName}  (INT {j.Recipe.INT}, yours {body.skills.INT})")) +
                          "\n\nEach attempt has a 50% failure chance. Continue?";
            ShowConfirm(message, () => BeginCraft(jobs));
        }

        private static Recipe FindRecipe(PlanStep step)
        {
            var recipes = Recipes.recipes;
            if (recipes == null || step?.Recipe == null) return null;

            if (int.TryParse(step.Recipe.Key, out var index) &&
                index >= 0 && index < recipes.Count)
            {
                var exact = recipes[index];
                if (exact?.result != null &&
                    exact.result.id == step.ResultId &&
                    exact.result.isLiquid == step.IsLiquid)
                    return exact;
            }

            foreach (var recipe in recipes)
                if (recipe?.result != null &&
                    recipe.result.id == step.ResultId &&
                    recipe.result.isLiquid == step.IsLiquid)
                    return recipe;

            return null;
        }

        private void BeginCraft(List<CraftJob> jobs)
        {
            Close();
            CUCoreUtils.StartCoroutine(CraftAllRoutine(jobs));
        }

        private IEnumerator CraftAllRoutine(List<CraftJob> jobs)
        {
            foreach (var job in jobs)
            {
                Plugin.Logger?.LogInfo($"AutoCraft step {job.Recipe.result.id} x{job.Crafts} " +
                                       $"(INT {job.Recipe.INT})");
                for (var i = 0; i < job.Crafts; i++)
                {
                    if (job.Recipe.GetItemsForRecipe() == null)
                    {
                        Plugin.Logger?.LogWarning($"AutoCraft missing for {job.Recipe.result.id} " +
                                                  $"craft {i + 1}/{job.Crafts}.");
                        CUCoreUtils.ShowAlert("Crafting stopped: missing materials.");
                        yield break;
                    }

                    var before = CountResult(job.Recipe.result);
                    job.Recipe.TryMake();
                    yield return null;

                    if (CountResult(job.Recipe.result) <= before)
                    {
                        Plugin.Logger?.LogWarning($"AutoCraft failed at {job.Recipe.result.id} " +
                                                  $"craft {i + 1}/{job.Crafts}.");
                        CUCoreUtils.ShowAlert("A craft failed; stopped.");
                        yield break;
                    }

                    yield return new WaitForSeconds(0.05f);
                }
            }

            CUCoreUtils.ShowAlert("Crafting complete.");
        }

        private static int CountResult(RecipeResult result)
        {
            if (result == null) return 0;

            var count = 0;
            foreach (var item in GameRecipes.GetAvailableItems())
            {
                if (result.isLiquid)
                {
                    var container = item.GetComponent<WaterContainerItem>();
                    if (container != null) count += Mathf.RoundToInt(container.AmountOf(result.id));
                }
                else if (item.id == result.id)
                {
                    count++;
                }
            }

            return count;
        }

        private void ShowConfirm(string message, Action onContinue)
        {
            pendingCraft = onContinue;
            var json = CUCoreUI.LoadEmbedded("UI/craftconfirm.cclui.json");
            if (string.IsNullOrEmpty(json))
            {
                pendingCraft = null;
                onContinue?.Invoke();
                return;
            }

            confirmScreen = CUCoreUI.Open(json, this);
            if (confirmScreen == null)
            {
                pendingCraft = null;
                onContinue?.Invoke();
                return;
            }

            confirmScreen.SetText("ConfirmText", message);
            confirmScreen.Closed += () =>
            {
                confirmScreen = null;
                pendingCraft = null;
            };
        }

        private void OnConfirmContinue()
        {
            var action = pendingCraft;
            pendingCraft = null;
            confirmScreen?.Close();
            confirmScreen = null;
            action?.Invoke();
        }

        private void OnConfirmCancel()
        {
            pendingCraft = null;
            confirmScreen?.Close();
            confirmScreen = null;
        }

        private sealed class CraftJob
        {
            public Recipe Recipe;
            public int Crafts;
        }

        private void Select(CraftGoal goal)
        {
            if (goal == null || screen == null) return;
            selected = goal;

            var title = goal.Name + (goal.IsLiquid ? " (liquid)" : string.Empty);
            screen.SetText("SelectedLabel", title);

            var available = GameRecipes.GetAvailableItems();
            var plan = Planner.Build(goal.Id, goal.IsLiquid, book, costs,
                qualityResolver, IsGathered, GameRecipes.BuildAvailability(available), toolResolver);
            RefreshMaterials(plan, available);
            RefreshSources(plan);
        }

        private bool IsGathered(string id)
        {
            // Start from the direct recipe: every intermediate is a base material
            // until the user explicitly expands it.
            if (selected != null && id.Equals(selected.Id, StringComparison.OrdinalIgnoreCase))
                return false;
            if (rawChoices.TryGetValue(id, out var gathered)) return gathered;
            return true;
        }

        private void SetSource(CraftableSource source, bool gathered)
        {
            if (source == null) return;
            rawChoices[source.Id] = gathered;
            if (selected != null) Select(selected);
        }

        private void RefreshList()
        {
            if (screen == null) return;
            screen.ClearSpawned("RecipeRow");

            var query = search.Trim();
            var visible = new List<CraftGoal>();
            foreach (var goal in goals)
            {
                if (query.Length > 0 &&
                    goal.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    goal.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var row = screen.Spawn("RecipeRow");
                if (row == null)
                {
                    Plugin.Logger?.LogWarning("Scav Craftatype: recipe row template missing.");
                    break;
                }

                row.SetText("RecipeName", goal.Name);
                SetIcon(row, "RecipeIcon", goal.Id, goal.IsLiquid);
                row.Tag = goal;
                row.OnClick("RecipeRow", () => OnRecipeRowClicked(row));
                visible.Add(goal);
            }

            if (selected != null &&
                visible.Any(g => g.Id == selected.Id && g.IsLiquid == selected.IsLiquid))
                Select(selected);
            else if (visible.Count > 0)
                Select(visible[0]);
            else
            {
                selected = null;
                screen.SetText("SelectedLabel", "No match");
                screen.SetText("TotalsText", "No matching craftable results.");
            }
        }

        private void RefreshMaterials(Plan plan, List<Item> available)
        {
            if (screen == null) return;
            screen.ClearSpawned("MaterialRow");

            var rows = 0;
            var materialIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var material in plan.Materials
                .OrderBy(m => m.IsLiquid)
                .ThenBy(m => GameRecipes.DisplayName(m.Id, m.IsLiquid), StringComparer.OrdinalIgnoreCase))
            {
                var row = screen.Spawn("MaterialRow");
                if (row == null) break;

                materialIds.Add(material.Id);
                rows++;
                row.SetText("MaterialText", FormatMaterial(material, available));
                SetIcon(row, "MaterialIcon", material.Id, material.IsLiquid);

                var info = row.GetObject("InfoIcon");
                var source = plan.Suppressed.FirstOrDefault(s => s.Id == material.Id);
                if (info == null) continue;

                info.SetActive(source != null);
                if (source == null) continue;

                var tip = info.GetComponent<UITooltip>() ?? info.AddComponent<UITooltip>();
                tip.skipLocale = true;
                tip.tipName = "Alternative recipe";
                var name = GameRecipes.DisplayName(material.Id, material.IsLiquid);
                tip.tipDesc = $"{name}: {FormatRecipe(source.Recipe)}";
            }

            var toolIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tool in plan.Tools.OrderBy(t => t.ItemId ?? t.QualityId, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(tool.ItemId) || materialIds.Contains(tool.ItemId)) continue;
                if (!toolIds.Add(tool.ItemId)) continue;

                var row = screen.Spawn("MaterialRow");
                if (row == null) break;

                rows++;
                var name = GameRecipes.DisplayName(tool.ItemId, false);
                var have = CountAvailable(tool.ItemId, false, tool.MinCondition, available,
                    tool.QualityId, tool.Level);
                row.SetText("MaterialText", FormatCount(name, 1, have, false, tool.MinCondition, "  (tool)"));
                SetIcon(row, "MaterialIcon", tool.ItemId, false);
                row.GetObject("InfoIcon")?.SetActive(false);
            }

            if (rows > 0) return;

            var empty = screen.Spawn("MaterialRow");
            if (empty == null) return;

            empty.SetText("MaterialText", "Nothing. This recipe is ready from the start.");
            empty.GetObject("InfoIcon")?.SetActive(false);
            empty.GetObject("MaterialIcon")?.SetActive(false);
        }

        private void RefreshSources(Plan plan)
        {
            if (screen == null) return;
            screen.ClearSpawned("SourceRow");

            var header = "SOURCES";
            var unresolved = plan.Tools
                .Where(t => string.IsNullOrEmpty(t.ItemId))
                .Select(ToolLabel)
                .ToList();
            if (unresolved.Count > 0)
                header += "   unresolved tools: " + string.Join(", ", unresolved);
            screen.SetText("SourceHeader", header);

            var sources = plan.Craftables
                .Where(c => !c.Id.Equals(plan.GoalId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => GameRecipes.DisplayName(c.Id, c.IsLiquid), StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (sources.Count == 0)
            {
                var empty = screen.Spawn("SourceRow");
                if (empty != null)
                {
                    empty.SetText("SourceDetail", "No intermediate choices.");
                    empty.GetObject("GatherToggle")?.SetActive(false);
                }
                return;
            }

            foreach (var source in sources)
            {
                var row = screen.Spawn("SourceRow");
                if (row == null) break;

                row.SetText("SourceDetail", GameRecipes.DisplayName(source.Id, source.IsLiquid));

                var toggle = row.Get<Toggle>("GatherToggle");
                if (toggle == null) continue;

                toggle.onValueChanged.RemoveAllListeners();
                toggle.SetIsOnWithoutNotify(IsGathered(source.Id));
                toggle.onValueChanged.AddListener(gathered => SetSource(source, gathered));
            }
        }

        private static string ToolLabel(QualityNeed tool)
        {
            if (!string.IsNullOrEmpty(tool.ItemId))
                return GameRecipes.DisplayName(tool.ItemId, false);

            return $"{tool.QualityId} {FormatAmount(tool.Level)}";
        }

        private static void SetIcon(CUCoreUIItem row, string elementId, string id, bool isLiquid)
        {
            var icon = row.GetObject(elementId);
            if (icon == null) return;

            var sprite = GameRecipes.GetIcon(id, isLiquid, out var color);
            icon.SetActive(sprite != null);
            if (sprite == null) return;

            row.SetSprite(elementId, sprite);
            var image = icon.GetComponent<UnityEngine.UI.Image>();
            if (image != null) image.color = color;
        }

        private static string FormatMaterial(MaterialNeed material, List<Item> available)
        {
            var have = CountAvailable(material.Id, material.IsLiquid, material.MinCondition, available,
                material.QualityId, material.QualityLevel);
            var name = GameRecipes.DisplayName(material.Id, material.IsLiquid);
            return FormatCount(name, material.Amount, have, material.IsLiquid, material.MinCondition,
                material.IsTool ? "  (tool)" : string.Empty);
        }

        private static double CountAvailable(string id, bool isLiquid, double minCondition,
            List<Item> available, string qualityId = null, double qualityLevel = 0)
        {
            double have = 0;
            foreach (var item in available)
            {
                if (item.condition + 1e-4 < minCondition) continue;

                if (isLiquid)
                {
                    var container = item.GetComponent<WaterContainerItem>();
                    if (container != null) have += container.AmountOf(id);
                }
                else if (!string.IsNullOrEmpty(qualityId)
                             ? HasQuality(item, qualityId, qualityLevel)
                             : item.id == id)
                {
                    have += 1;
                }
            }

            return have;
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

        private static string FormatCount(string name, double need, double have, bool isLiquid,
            double minCondition, string suffix)
        {
            var enough = have + 1e-4 >= need;
            var color = enough ? "#7CFC00" : "#FF5555";
            var haveText = $"<color={color}>{FormatAmount(have)}</color>";

            if (isLiquid)
                return $"{haveText}/{FormatAmount(need)} mL  {name}{suffix}";

            return $"{haveText}/{FormatAmount(need)}  {name}{FormatCondition(minCondition)}{suffix}";
        }

        private static string FormatRecipe(RecipeDef recipe)
        {
            if (recipe?.Ingredients == null || recipe.Ingredients.Count == 0)
                return "no ingredients";

            var order = new List<string>();
            var groups = new Dictionary<string, IngredientGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var ingredient in recipe.Ingredients)
            {
                if (ingredient == null) continue;

                var key = ingredient.IsQuality
                    ? $"Q:{ingredient.QualityId}:{ingredient.Consumed}"
                    : $"{(ingredient.IsLiquid ? "L" : "I")}:{ingredient.ItemId}:{ingredient.Consumed}";

                if (!groups.TryGetValue(key, out var group))
                {
                    group = new IngredientGroup { Ingredient = ingredient };
                    groups[key] = group;
                    order.Add(key);
                }

                group.Amount += ingredient.Amount;
                group.Slots++;
            }

            var parts = new List<string>();
            foreach (var key in order)
            {
                var group = groups[key];
                var ingredient = group.Ingredient;
                if (ingredient.IsQuality)
                {
                    var count = group.Slots > 1 ? $"{group.Slots}x " : string.Empty;
                    parts.Add(ingredient.Consumed
                        ? $"{count}any {ingredient.QualityId} item"
                        : $"{ingredient.QualityId} tool");
                    continue;
                }

                var name = GameRecipes.DisplayName(ingredient.ItemId, ingredient.IsLiquid);
                parts.Add(ingredient.IsLiquid
                    ? $"{FormatAmount(group.Amount)} mL {name}"
                    : $"{FormatAmount(group.Amount)}x {name}");
            }

            return string.Join(" + ", parts);
        }

        private sealed class IngredientGroup
        {
            public IngredientDef Ingredient;
            public double Amount;
            public int Slots;
        }

        private static string FormatAmount(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string FormatCondition(double condition)
        {
            if (condition <= 0.0001) return string.Empty;
            return $"  ({Math.Round(condition * 100)}%+ condition)";
        }
    }
}

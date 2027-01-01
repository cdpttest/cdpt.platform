using System.Reflection;
using System.Xml.Linq;
using CDPT.Contracts.Authoring;
using CDPT.Runner.Host.Engine;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>Loads, edits and saves OpenTAP TestPlans in the authoring runner process.</summary>
public sealed class PlanEditor
{
    public TestPlan? Plan { get; private set; }
    public string? PlanPath { get; private set; }
    private IReadOnlyList<AuthoringPlanIssue> _issues = [];
    // A valid resource selection replaces the missing value in the plan immediately,
    // but the warning is only dismissed when the user explicitly applies that Step.
    private readonly HashSet<(Guid StepId, string Parameter)> _issuesResolvedForApply = [];
    private IReadOnlyList<string> _warnings = [];
    private readonly Dictionary<Guid, AnnotationCollection> _annotations = [];

    public AuthoringPlanDocument NewPlan(string fileName)
    {
        Plan = new TestPlan();
        PlanPath = fileName;
        _issues = [];
        _issuesResolvedForApply.Clear();
        _warnings = [];
        _annotations.Clear();
        return ToDocument();
    }

    public AuthoringPlanDocument LoadPlan(string path)
    {
        // Authoring defers the initial plugin scan, but loading a plan needs every
        // referenced step type. Force the scan now so net48 and net8 behave alike.
        // Authoring defers the initial plugin scan. Loading a plan needs all referenced
        // step types, so force one scan after OpenTapEnvironment has configured the dirs.
        OpenTapEngine.EnsurePluginSearch();
        var loaded = PlanLoader.LoadForEditing(path);
        Plan = loaded.Plan;
        PlanPath = path;
        _issues = loaded.Issues;
        _issuesResolvedForApply.Clear();
        _warnings = loaded.Warnings;
        _annotations.Clear();
        // Opening a large plan should not annotate every Step up front. The first
        // Step is enough for the initial editor view; other Steps load lazily
        // through GetMultiAnnotations when selected.
        return ToDocument(Plan.Steps.FirstOrDefault()?.Id);
    }

    public AuthoringPlanDocument SavePlan(string path)
    {
        if (Plan == null) throw new InvalidOperationException("No plan is loaded.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        Plan.Save(path);
        PlanPath = path;
        _issues = [];
        _issuesResolvedForApply.Clear();
        _warnings = [];
        return ToDocument();
    }

    private static string IssueParameter(AuthoringPlanIssue issue)
    {
        var parameter = issue.Parameter;
        if (!string.IsNullOrWhiteSpace(parameter)) return parameter!;
        var separator = issue.Message.IndexOf(':');
        return separator > 0 ? issue.Message.Substring(0, separator).Trim() : string.Empty;
    }

    private void SetResourceIssueSelected(Guid stepId, string parameter, bool selected)
    {
        foreach (var issue in _issues.Where(issue =>
                     issue.StepId == stepId
                     && string.Equals(IssueParameter(issue), parameter, StringComparison.OrdinalIgnoreCase)))
        {
            var key = (stepId, IssueParameter(issue));
            if (selected) _issuesResolvedForApply.Add(key);
            else _issuesResolvedForApply.Remove(key);
        }
    }

    public AuthoringPlanDocument AddStep(Guid? parentStepId, Guid? afterStepId, string typeName, string? name)
    {
        var plan = RequirePlan();
        var type = PluginManager.LocateType(typeName) ?? Type.GetType(typeName)
            ?? throw new InvalidOperationException($"Test step type '{typeName}' was not found. Is the package installed?");
        if (!typeof(ITestStep).IsAssignableFrom(type))
            throw new InvalidOperationException($"Type '{typeName}' is not an OpenTAP test step.");

        var step = (ITestStep)Activator.CreateInstance(type)!;
        step.Name = string.IsNullOrWhiteSpace(name) ? type.Name : name;
        if (parentStepId is { } parentId)
        {
            var parent = FindStep(parentId) ?? throw new InvalidOperationException("Parent step was not found.");
            parent.ChildTestSteps.Add(step);
        }
        else if (afterStepId is { } afterId)
        {
            var after = FindStep(afterId) ?? throw new InvalidOperationException("Reference step was not found.");
            var list = after.Parent is ITestStep parentStep ? parentStep.ChildTestSteps : plan.Steps;
            var index = list.IndexOf(after);
            if (index < 0) throw new InvalidOperationException("Reference step could not be located in its parent list.");
            list.Insert(index + 1, step);
        }
        else
        {
            plan.Steps.Add(step);
        }

        return ToDocument();
    }

    public AuthoringPlanDocument RemoveStep(Guid stepId)
    {
        var plan = RequirePlan();
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        var removedIds = new HashSet<Guid>();
        CollectStepIds(step, removedIds);
        var parent = step.Parent;
        if (parent is ITestStep parentStep)
        {
            parentStep.ChildTestSteps.Remove(step);
        }
        else
        {
            plan.Steps.Remove(step);
        }

        // Removed steps (and their descendants) must not leave warnings, annotation or
        // "resolved for apply" state behind for a future step that reuses an identity.
        foreach (var id in removedIds)
        {
            _annotations.Remove(id);
            _issuesResolvedForApply.RemoveWhere(key => key.StepId == id);
        }
        _issues = _issues.Where(issue => !removedIds.Contains(issue.StepId)).ToArray();

        return ToDocument();
    }

    private static void CollectStepIds(ITestStep step, HashSet<Guid> ids)
    {
        ids.Add(step.Id);
        foreach (var child in step.ChildTestSteps.OfType<ITestStep>())
            CollectStepIds(child, ids);
    }

    public AuthoringStepXmlResponse GetStepXml(Guid stepId)
    {
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        return new AuthoringStepXmlResponse(new TapSerializer().SerializeToString(step));
    }

    public AuthoringPlanDocument PasteStep(AuthoringPasteStepRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Xml))
            throw new InvalidOperationException("Clipboard XML is empty.");

        XElement element;
        try
        {
            element = XElement.Parse(request.Xml, LoadOptions.PreserveWhitespace);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Clipboard XML could not be parsed: {ex.Message}", ex);
        }

        // A copied step keeps its original Id. Removing it lets OpenTAP assign fresh
        // identities to the pasted step and all of its child steps. Only TestStep
        // elements are touched so unrelated plugin XML Ids remain intact.
        foreach (var node in element.DescendantsAndSelf()
                     .Where(node => string.Equals(node.Name.LocalName, "TestStep", StringComparison.OrdinalIgnoreCase)
                         || node == element))
        {
            node.Attribute("Id")?.Remove();
        }

        object? parsed = null;
        var serializer = new TapSerializer();
        if (!serializer.Deserialize(element, value => parsed = value, typeof(ITestStep))
            || parsed is not ITestStep pasted)
            throw new InvalidOperationException("Clipboard XML does not contain a valid TestStep.");

        var plan = RequirePlan();
        if (request.AfterStepId is { } afterStepId)
        {
            var after = FindStep(afterStepId) ?? throw new InvalidOperationException("Paste target step was not found.");
            var list = after.Parent is ITestStep parentStep ? parentStep.ChildTestSteps : plan.Steps;
            var index = list.IndexOf(after);
            if (index < 0) throw new InvalidOperationException("Paste target step could not be located.");
            list.Insert(index + 1, pasted);
        }
        else
        {
            plan.Steps.Add(pasted);
        }

        return ToDocument();
    }

    public AuthoringPlanDocument MoveStep(Guid stepId, string direction)
    {
        var plan = RequirePlan();
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        var list = step.Parent is ITestStep parentStep ? parentStep.ChildTestSteps : plan.Steps;
        var index = list.IndexOf(step);
        if (index < 0) throw new InvalidOperationException("Step could not be located in its parent list.");
        var target = direction.Equals("up", StringComparison.OrdinalIgnoreCase) ? index - 1 : index + 1;
        if (target < 0 || target >= list.Count) return ToDocument();
        list.RemoveAt(index);
        list.Insert(target, step);
        return ToDocument();
    }

    public AuthoringPlanDocument MoveStepTo(Guid stepId, AuthoringMoveStepToRequest request)
    {
        var plan = RequirePlan();
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        var target = FindStep(request.TargetStepId) ?? throw new InvalidOperationException("Target step was not found.");
        if (step.Id == target.Id) return ToDocument();

        // Moving a parent into one of its own descendants would create a cycle.
        for (var parent = target.Parent as ITestStep; parent != null; parent = parent.Parent as ITestStep)
        {
            if (parent.Id == step.Id)
                throw new InvalidOperationException("A step cannot be moved into one of its own children.");
        }

        var position = (request.Position ?? "after").Trim().ToLowerInvariant();
        if (position is not ("before" or "after" or "child"))
            throw new ArgumentException($"Unsupported move position '{request.Position}'.");

        if (position == "child" && !CanAcceptChildren(target))
            throw new InvalidOperationException($"Step '{target.Name}' cannot contain child steps.");

        var sourceList = step.Parent is ITestStep sourceParent ? sourceParent.ChildTestSteps : plan.Steps;
        sourceList.Remove(step);

        if (position == "child")
        {
            target.ChildTestSteps.Add(step);
        }
        else
        {
            var targetList = target.Parent is ITestStep targetParent ? targetParent.ChildTestSteps : plan.Steps;
            var index = targetList.IndexOf(target);
            if (index < 0) throw new InvalidOperationException("Target step could not be located in its parent list.");
            targetList.Insert(position == "before" ? index : index + 1, step);
        }

        return ToDocument();
    }

    public AuthoringPlanDocument UpdateStep(Guid stepId, string? name, bool? enabled)
    {
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        if (!string.IsNullOrWhiteSpace(name)) step.Name = name;
        if (enabled.HasValue) step.Enabled = enabled.Value;
        return ToDocument();
    }

    public AuthoringPlanDocument ApplyStep(Guid stepId, AuthoringApplyStepRequest request)
    {
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        if (!string.IsNullOrWhiteSpace(request.Name)) step.Name = request.Name;
        if (request.Enabled.HasValue) step.Enabled = request.Enabled.Value;
        foreach (var parameter in request.Parameters ?? [])
        {
            PluginCatalog.SetParameter(step, parameter.Parameter, parameter.Value);
            var hasValue = ResourceSelection.HasExplicitValue(parameter.Value);
            // null keeps the legacy Apply contract for non-UI clients. The editor always
            // sends an explicit boolean, so a pre-populated or refreshed draft cannot
            // masquerade as an operator's resource choice.
            if (!hasValue) SetResourceIssueSelected(stepId, parameter.Parameter, false);
            else if (parameter.UserSelected != false) SetResourceIssueSelected(stepId, parameter.Parameter, true);
        }
        _annotations.Remove(stepId);
        // Applying unrelated edits must not hide an unresolved resource warning.
        // Only issues whose resource was replaced with a valid selection are closed here.
        var resolved = _issues.Where(issue => issue.StepId == stepId
                && _issuesResolvedForApply.Contains((stepId, IssueParameter(issue))))
            .ToArray();
        _issues = _issues.Where(issue => !resolved.Contains(issue)).ToArray();
        foreach (var issue in resolved) _issuesResolvedForApply.Remove((stepId, IssueParameter(issue)));
        // Only the applied Step needs details; this keeps Apply Step cheap on long plans.
        return ToDocument(stepId);
    }

    public IReadOnlyList<AuthoringAnnotationNode> GetMultiAnnotations(IReadOnlyList<Guid> stepIds)
    {
        var steps = stepIds.Select(FindStep).Where(step => step != null).Cast<ITestStep>().ToArray();
        if (steps.Length == 0) return [];
        if (steps.Length == 1) return AnnotationSerializer.Describe(steps[0]);
        return AnnotationSerializer.Describe(steps.Cast<object>().ToArray());
    }

    public AuthoringPlanDocument SetMultiAnnotation(AuthoringMultiSetAnnotationRequest request)
    {
        var steps = request.StepIds.Select(FindStep).Where(step => step != null).Cast<ITestStep>().ToArray();
        if (steps.Length == 0) throw new InvalidOperationException("No steps were selected.");
        var root = AnnotationCollection.Annotate(steps.Cast<object>().ToArray());
        var member = root.Get<IMembersAnnotation>()?.Members
            .FirstOrDefault(candidate => string.Equals(
                candidate.Get<IMemberAnnotation>()?.Member.Name,
                request.Member,
                StringComparison.OrdinalIgnoreCase));
        if (member == null) throw new InvalidOperationException($"Annotation member '{request.Member}' was not found.");
        var previousValue = ReadString(member);
        AnnotationCollection[]? previousMultiSelection = null;
        if (request.Values != null)
        {
            var multi = member.Get<IMultiSelectAnnotationProxy>()
                ?? throw new InvalidOperationException($"Annotation '{request.Member}' is not multi-select.");
            previousMultiSelection = ResolveMultiSelection(member, request.Member, request.Values);
        }
        else
        {
            if (!SetString(member, request.Value ?? string.Empty))
                throw new InvalidOperationException($"Annotation member '{request.Member}' is not string-editable.");
        }
        try
        {
            root.Write();
            root.Read();
        }
        catch when (previousMultiSelection != null)
        {
            RestoreMultiSelection(root, member, previousMultiSelection);
            throw;
        }
        var writeErrors = member.GetAll<IErrorAnnotation>()
            .SelectMany(error => error.Errors)
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (writeErrors.Length > 0)
        {
            if (previousMultiSelection != null)
            {
                RestoreMultiSelection(root, member, previousMultiSelection);
            }
            else
            {
                if (previousValue != null)
                {
                    SetString(member, previousValue);
                    root.Write();
                    root.Read();
                }
            }
            throw new InvalidOperationException(string.Join("; ", writeErrors));
        }
        foreach (var step in steps) _annotations.Remove(step.Id);
        return ToDocument();
    }

    public AuthoringPlanDocument SetAnnotation(Guid stepId, AuthoringSetAnnotationRequest request)
    {
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        var root = AnnotationsFor(step);
        var member = root.Get<IMembersAnnotation>()?.Members
            .FirstOrDefault(candidate => string.Equals(
                candidate.Get<IMemberAnnotation>()?.Member.Name,
                request.Member,
                StringComparison.OrdinalIgnoreCase));
        if (member == null)
            throw new InvalidOperationException($"Annotation member '{request.Member}' was not found.");

        if (string.Equals(request.Member, "BreakConditions", StringComparison.OrdinalIgnoreCase)
            && step is ITestStepParent breakStep)
        {
            var raw = request.IsEnabled == false
                ? nameof(BreakCondition.Inherit)
                : request.Value ?? nameof(BreakCondition.Inherit);
            if (!Enum.TryParse<BreakCondition>(raw, ignoreCase: true, out var condition))
                throw new InvalidOperationException($"Unknown BreakCondition '{raw}'.");
            BreakConditionProperty.SetBreakCondition(breakStep, condition);
            root.Read();
            return ToDocument(request.Compact ? stepId : null);
        }

        var enabledValue = member.Get<IEnabledValueAnnotation>();
        string? previousEnabled = null;
        if (enabledValue != null && request.IsEnabled.HasValue)
        {
            previousEnabled = ReadString(enabledValue.IsEnabled);
            SetString(enabledValue.IsEnabled, request.IsEnabled.Value ? "true" : "false");
        }

        AnnotationCollection? editedTarget = null;
        string? previousValue = null;
        AnnotationCollection[]? previousMultiSelection = null;

        if (request.Values != null && request.Operation == null)
        {
            var target = enabledValue?.Value ?? member;
            editedTarget = target;
            var multi = target.Get<IMultiSelectAnnotationProxy>()
                ?? throw new InvalidOperationException($"Annotation '{request.Member}' is not multi-select.");
            var available = target.Get<IAvailableValuesAnnotationProxy>()?.AvailableValues?.ToArray()
                ?? target.Get<IAvailableValuesAnnotation>()?.AvailableValues?
                    .OfType<AnnotationCollection>()
                    .ToArray()
                ?? [];
            if (available.Length == 0)
                throw new InvalidOperationException($"Annotation '{request.Member}' has no available values.");
            var byValue = available
                .GroupBy(ChoiceValue, StringComparer.Ordinal)
                .Where(group => group.Key != null)
                .ToDictionary(group => group.Key!, group => group.First(), StringComparer.Ordinal);
            var selected = new List<AnnotationCollection>();
            foreach (var value in request.Values.Distinct(StringComparer.Ordinal))
            {
                if (!byValue.TryGetValue(value, out var choice))
                    throw new InvalidOperationException($"Value '{value}' is not available for '{request.Member}'.");
                selected.Add(choice);
            }
            previousMultiSelection = multi.SelectedValues?.ToArray() ?? [];
            multi.SelectedValues = selected;
        }
        else if (string.Equals(request.Operation, "setresources", StringComparison.OrdinalIgnoreCase))
        {
            PluginCatalog.SetParameter(step, request.Member, request.Value);
            root.Read();
            SetResourceIssueSelected(stepId, request.Member, !string.IsNullOrWhiteSpace(request.Value));
            return ToDocument(request.Compact ? stepId : null);
        }
        else if (request.Operation == null
                 && _issues.Any(issue => issue.StepId == stepId
                     && string.Equals(IssueParameter(issue), request.Member, StringComparison.OrdinalIgnoreCase)))
        {
            // A missing resource leaves the CLR property null. OpenTAP's stock resource
            // annotation cannot assign a replacement in that state (its AvailableValues
            // enumeration dereferences null). Resolve the choice against the active Bench
            // profile and write the property directly, just as the explicit resource path
            // used by collection cells does.
            PluginCatalog.SetParameter(step, request.Member, request.Value);
            root.Read();
            _annotations[step.Id] = root;
            SetResourceIssueSelected(stepId, request.Member, !string.IsNullOrWhiteSpace(request.Value));
            return ToDocument(request.Compact ? stepId : null);
        }
        else if (string.Equals(request.Operation, "setnested", StringComparison.OrdinalIgnoreCase))
        {
            var collection = member.Get<ICollectionAnnotation>()
                ?? throw new InvalidOperationException($"Annotation '{request.Member}' is not a collection.");
            var elements = collection.AnnotatedElements.ToList();
            if (request.Index is not { } rowIndex || rowIndex < 0 || rowIndex >= elements.Count)
                throw new ArgumentOutOfRangeException(nameof(request.Index));
            var cell = elements[rowIndex].Get<IMembersAnnotation>()?.Members
                .FirstOrDefault(candidate => string.Equals(
                    candidate.Get<IMemberAnnotation>()?.Member.Name,
                    request.Column,
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Collection column '{request.Column}' was not found.");
            var nested = cell.Get<IMembersAnnotation>()?.Members
                .FirstOrDefault(candidate => string.Equals(
                    candidate.Get<IMemberAnnotation>()?.Member.Name,
                    request.NestedMember,
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Nested annotation '{request.NestedMember}' was not found.");
            editedTarget = nested;
            previousValue = ReadString(nested);
            if (!SetString(nested, request.Value ?? string.Empty))
                throw new InvalidOperationException($"Nested annotation '{request.NestedMember}' is not string-editable.");
            collection.AnnotatedElements = elements;
        }
        else if (string.Equals(request.Operation, "invoke", StringComparison.OrdinalIgnoreCase))
        {
            var method = member.Get<IMethodAnnotation>()
                ?? throw new InvalidOperationException($"Annotation '{request.Member}' has no invokable method.");
            method.Invoke();
        }
        else if (string.Equals(request.Operation, "invokemenu", StringComparison.OrdinalIgnoreCase))
        {
            var menu = member.OfType<MenuAnnotation>().FirstOrDefault()
                ?? throw new InvalidOperationException($"Annotation '{request.Member}' has no menu.");
            var item = menu.MenuItems.ElementAtOrDefault(request.MenuIndex ?? -1)
                ?? throw new ArgumentOutOfRangeException(nameof(request.MenuIndex));
            item.Get<IMethodAnnotation>()?.Invoke();
        }
        else if (request.Operation != null)
        {
            var operationResult = ApplyCollectionOperation(member, request);
            editedTarget = operationResult.EditedTarget;
            previousValue = operationResult.PreviousValue;
        }
        else if (request.Value != null)
        {
            var target = enabledValue?.Value ?? member;
            editedTarget = target;
            previousValue = ReadString(target);
            if (!SetString(target, request.Value))
            {
                // Preserve the existing reflection-based path for annotations that do not
                // expose IStringValueAnnotation (custom/plugin-defined proxy annotations).
                PluginCatalog.SetParameter(step, request.Member, request.Value);
            }
        }

        try
        {
            root.Write();
            root.Read();
        }
        catch (Exception writeError)
        {
            try
            {
                if (previousEnabled != null && enabledValue != null)
                    SetString(enabledValue.IsEnabled, previousEnabled);
                if (previousMultiSelection != null)
                    RestoreMultiSelection(root, editedTarget!, previousMultiSelection);
                else if (previousValue != null && editedTarget != null)
                {
                    SetString(editedTarget, previousValue);
                    root.Write();
                    root.Read();
                }
                else if (previousEnabled != null)
                {
                    root.Write();
                    root.Read();
                }
            }
            catch (Exception rollbackError)
            {
                throw new InvalidOperationException("Annotation update failed and its previous value could not be restored.", new AggregateException(writeError, rollbackError));
            }
            throw;
        }

        if (editedTarget != null)
        {
            // Plugin annotations such as LimitsStringAnnotation report format/range errors
            // through IErrorAnnotation instead of throwing. Surface them as a failed write
            // and restore the previous value so an invalid draft never reaches the plan.
            var writeErrors = editedTarget.GetAll<IErrorAnnotation>()
                .SelectMany(error => error.Errors)
                .Where(error => !string.IsNullOrWhiteSpace(error))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (writeErrors.Length > 0)
            {
                if (previousMultiSelection != null)
                {
                    if (previousEnabled != null && enabledValue != null)
                        SetString(enabledValue.IsEnabled, previousEnabled);
                    RestoreMultiSelection(root, editedTarget, previousMultiSelection);
                }
                else if (previousValue != null)
                {
                    SetString(editedTarget, previousValue);
                    if (previousEnabled != null && enabledValue != null)
                        SetString(enabledValue.IsEnabled, previousEnabled);
                    root.Write();
                    root.Read();
                }
                throw new InvalidOperationException(string.Join("; ", writeErrors));
            }
        }

        _annotations[step.Id] = root;
        SetResourceIssueSelected(step.Id, request.Member, !string.IsNullOrWhiteSpace(request.Value));
        return ToDocument(request.Compact ? stepId : null);
    }

    private static AnnotationCollection[] ResolveMultiSelection(
        AnnotationCollection target,
        string memberName,
        IReadOnlyList<string> values)
    {
        var multi = target.Get<IMultiSelectAnnotationProxy>()
            ?? throw new InvalidOperationException($"Annotation '{memberName}' is not multi-select.");
        var available = target.Get<IAvailableValuesAnnotationProxy>()?.AvailableValues?.ToArray()
            ?? target.Get<IAvailableValuesAnnotation>()?.AvailableValues?
                .OfType<AnnotationCollection>()
                .ToArray()
            ?? [];
        if (available.Length == 0)
            throw new InvalidOperationException($"Annotation '{memberName}' has no available values.");
        var byValue = available
            .GroupBy(ChoiceValue, StringComparer.Ordinal)
            .Where(group => group.Key != null)
            .ToDictionary(group => group.Key!, group => group.First(), StringComparer.Ordinal);
        var selected = new List<AnnotationCollection>();
        foreach (var value in values.Distinct(StringComparer.Ordinal))
        {
            if (!byValue.TryGetValue(value, out var choice))
                throw new InvalidOperationException($"Value '{value}' is not available for '{memberName}'.");
            selected.Add(choice);
        }
        var previous = multi.SelectedValues?.ToArray() ?? [];
        multi.SelectedValues = selected;
        return previous;
    }

    private static void RestoreMultiSelection(
        AnnotationCollection root,
        AnnotationCollection target,
        AnnotationCollection[] previousSelection)
    {
        var multi = target.Get<IMultiSelectAnnotationProxy>()
            ?? throw new InvalidOperationException("The annotation is no longer multi-select and cannot be rolled back.");
        multi.SelectedValues = previousSelection;
        root.Write();
        root.Read();
    }

    private static string? ChoiceValue(AnnotationCollection choice)
    {
        try
        {
            return ReadString(choice) ?? choice.Source?.ToString();
        }
        catch
        {
            return choice.Source?.ToString();
        }
    }

    private static void InsertCollectionElement(
        AnnotationCollection member,
        ICollectionAnnotation collection,
        List<AnnotationCollection> elements,
        int index,
        AnnotationCollection newElement)
    {
        var value = newElement.Get<IObjectValueAnnotation>()?.Value;
        if (member.Get<IObjectValueAnnotation>()?.Value is System.Collections.IList list
            && !list.IsReadOnly
            && !list.IsFixedSize)
        {
            if (value != null || !list.GetType().IsGenericType || !list.GetType().GetGenericArguments()[0].IsValueType)
            {
                list.Insert(index, value);
                elements.Insert(index, newElement);
                collection.AnnotatedElements = elements;
                return;
            }
        }

        elements.Insert(index, newElement);
        collection.AnnotatedElements = elements;
    }

    private static string? ReadString(AnnotationCollection annotation)
    {
        try { return annotation.Get<IStringValueAnnotation>()?.Value; }
        catch { return null; }
    }

    private static bool SetString(AnnotationCollection annotation, string value)
    {
        var stringValue = annotation.Get<IStringValueAnnotation>();
        if (stringValue == null) return false;
        stringValue.Value = value;
        return true;
    }

    private static (AnnotationCollection? EditedTarget, string? PreviousValue) ApplyCollectionOperation(
        AnnotationCollection member,
        AuthoringSetAnnotationRequest request)
    {
        var collection = member.Get<ICollectionAnnotation>()
            ?? throw new InvalidOperationException($"Annotation '{request.Member}' is not a collection.");
        var elements = collection.AnnotatedElements.ToList();
        switch (request.Operation?.ToLowerInvariant())
        {
            case "add":
                InsertCollectionElement(member, collection, elements, elements.Count, collection.NewElement());
                break;
            case "insert":
                if (request.Index is not { } insertIndex || insertIndex < 0 || insertIndex >= elements.Count)
                    throw new ArgumentOutOfRangeException(nameof(request.Index));
                InsertCollectionElement(member, collection, elements, insertIndex + 1, collection.NewElement());
                break;
            case "remove":
                if (request.Index is not { } removeIndex || removeIndex < 0 || removeIndex >= elements.Count)
                    throw new ArgumentOutOfRangeException(nameof(request.Index));
                if (member.Get<IObjectValueAnnotation>()?.Value is System.Collections.IList sourceList
                    && !sourceList.IsReadOnly && !sourceList.IsFixedSize)
                {
                    sourceList.RemoveAt(removeIndex);
                }
                elements.RemoveAt(removeIndex);
                collection.AnnotatedElements = elements;
                break;
            case "setcell":
                if (request.Index is not { } rowIndex || rowIndex < 0 || rowIndex >= elements.Count)
                    throw new ArgumentOutOfRangeException(nameof(request.Index));
                var cellMember = elements[rowIndex].Get<IMembersAnnotation>()?.Members
                    .FirstOrDefault(candidate => string.Equals(
                        candidate.Get<IMemberAnnotation>()?.Member.Name,
                        request.Column,
                        StringComparison.OrdinalIgnoreCase));
                var target = cellMember ?? elements[rowIndex];
                var previousValue = ReadString(target);
                if (!SetString(target, request.Value ?? string.Empty))
                    throw new InvalidOperationException($"Collection column '{request.Column}' is not string-editable.");
                collection.AnnotatedElements = elements;
                return (target, previousValue);
            default:
                throw new InvalidOperationException($"Unknown collection operation '{request.Operation}'.");
        }

        return (null, null);
    }

    public AuthoringPlanDocument SetParameter(Guid stepId, string parameter, string? value)
    {
        var step = FindStep(stepId) ?? throw new InvalidOperationException("Step was not found.");
        PluginCatalog.SetParameter(step, parameter, value);
        _annotations.Remove(stepId);
        SetResourceIssueSelected(stepId, parameter, !string.IsNullOrWhiteSpace(value));
        return ToDocument();
    }

    public IReadOnlyList<AuthoringParameterInfo> GetParameters() => ParameterSupport.Describe(RequirePlan());

    public AuthoringPlanDocument CreateParameter(AuthoringCreateParameterRequest request)
    {
        var step = FindStep(request.StepId) ?? throw new InvalidOperationException("Step was not found.");
        var member = ParameterSupport.FindMember(step, request.Member);
        ParameterSupport.Create(step, member, request.ScopeStepId, request.Name);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringPlanDocument UpdateParameter(AuthoringUpdateParameterRequest request)
    {
        ParameterSupport.Update(RequirePlan(), request.ScopeStepId, request.Name, request.Value);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringPlanDocument DeleteParameter(AuthoringDeleteParameterRequest request)
    {
        ParameterSupport.Delete(RequirePlan(), request.ScopeStepId, request.Name);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringPlanDocument UnbindParameter(AuthoringUnbindParameterRequest request)
    {
        ParameterSupport.Unbind(RequirePlan(), request.ScopeStepId, request.Name, request.StepId, request.Member);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringInputOutputDocument GetInputOutput() => InputOutputSupport.Describe(RequirePlan());

    public IReadOnlyList<AuthoringAvailableOutput> GetAvailableOutputs(Guid stepId, string member) =>
        InputOutputSupport.AvailableOutputs(RequirePlan(), stepId, member);

    public AuthoringPlanDocument AssignInputOutput(AuthoringAssignInputOutputRequest request)
    {
        InputOutputSupport.Assign(RequirePlan(), request.InputStepId, request.InputMember, request.OutputStepId, request.OutputMember);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringPlanDocument UnassignInputOutput(AuthoringUnassignInputOutputRequest request)
    {
        InputOutputSupport.Unassign(RequirePlan(), request.InputStepId, request.InputMember);
        InvalidateAnnotations();
        return ToDocument();
    }

    public AuthoringPlanDocument SetInputReference(AuthoringSetInputReferenceRequest request)
    {
        InputOutputSupport.SetReference(RequirePlan(), request.StepId, request.Member, request.SourceStepId, request.SourceMember);
        InvalidateAnnotations();
        return ToDocument();
    }

    public ITestStep? FindStep(Guid stepId)
    {
        var plan = RequirePlan();
        return plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All).FirstOrDefault(step => step.Id == stepId);
    }

    public AuthoringPlanDocument ToDocument(Guid? annotationsStepId = null)
    {
        var plan = RequirePlan();
        var inputOutput = InputOutputSupport.Describe(plan);
        // OpenTAP derives TestPlan.Name from Path and exposes no independent setter. Use the
        // validated plan filename for a new plan too (OpenTAP's Name is still "Untitled" until
        // its first Save), and let Save/Save As consistently determine the persisted name.
        var planName = string.IsNullOrWhiteSpace(PlanPath)
            ? plan.Name
            : Path.GetFileNameWithoutExtension(PlanPath);
        return new AuthoringPlanDocument(
            PlanPath == null ? null : Path.GetFileName(PlanPath),
            planName,
            PlanPath,
            plan.Steps.Select(step => ToNode(step, annotationsStepId)).ToArray(),
            _issues,
            _warnings,
            ParameterSupport.Describe(plan),
            inputOutput.Links,
            inputOutput.References);
    }

    private AuthoringStepNode ToNode(ITestStep step, Guid? annotationsStepId = null)
    {
        var includeDetails = annotationsStepId == null || annotationsStepId == step.Id;
        return new AuthoringStepNode(
            step.Id,
            step.Name,
            step.TypeName,
            GetDisplayName(step),
            step.Enabled,
            BuildPath(step),
            includeDetails ? DescribeParametersForEditing(step) : [],
            step.ChildTestSteps.Select(child => ToNode(child, annotationsStepId)).ToArray(),
            step.GetType().FullName,
            CanAcceptChildren(step),
            includeDetails ? AnnotationSerializer.Describe(step) : null,
            (step.Parent as ITestStep)?.Id);
    }

    private static bool CanAcceptChildren(ITestStep step)
    {
        if (step.ChildTestSteps.IsReadOnly) return false;
        var type = step.GetType();
        return type.GetCustomAttributes(typeof(AllowAnyChildAttribute), true).Length > 0
            || type.GetCustomAttributes(typeof(AllowChildrenOfTypeAttribute), true).Length > 0;
    }

    private static string GetDisplayName(ITestStep step)
    {
        var display = step.GetType().GetCustomAttributes(typeof(DisplayAttribute), true).OfType<DisplayAttribute>().FirstOrDefault();
        return display?.Name ?? step.TypeName;
    }

    private IReadOnlyList<AuthoringPluginParameter> DescribeParametersForEditing(ITestStep step)
    {
        var parameters = PluginCatalog.DescribeParameters(step);
        var unresolved = _issues
            .Where(issue => issue.StepId == step.Id)
            .Select(IssueParameter)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (unresolved.Count == 0) return parameters;
        // OpenTAP can expose a constructor/default resource even though the XML that
        // was opened referenced a missing one. Never present that fallback as the
        // operator's selection. The real property stays untouched until they apply.
        return parameters.Select(parameter =>
            unresolved.Contains(parameter.Name) && IsResourceParameter(parameter.TypeName)
                ? parameter with { Value = string.Empty }
                : parameter).ToArray();
    }

    private static bool IsResourceParameter(string typeName) =>
        typeName is "resource" or "resource-list";

    private static string BuildPath(ITestStep step)
    {
        var parts = new Stack<string>();
        ITestStepParent current = step;
        while (current is ITestStep currentStep)
        {
            parts.Push(currentStep.Name);
            current = currentStep.Parent;
        }

        return string.Join(" / ", parts);
    }

    private AnnotationCollection AnnotationsFor(ITestStep step)
    {
        if (_annotations.TryGetValue(step.Id, out var cached)) return cached;
        var annotations = AnnotationCollection.Annotate(step);
        _annotations[step.Id] = annotations;
        return annotations;
    }

    private void InvalidateAnnotations() => _annotations.Clear();

    private TestPlan RequirePlan() => Plan ?? throw new InvalidOperationException("No test plan is loaded.");
}

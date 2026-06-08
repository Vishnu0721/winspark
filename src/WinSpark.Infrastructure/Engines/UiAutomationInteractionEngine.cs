using System.Runtime.InteropServices;
using System.Windows.Automation;
using AutomationCondition = System.Windows.Automation.Condition;
using Microsoft.Extensions.Logging;
using WinSpark.Domain.Enums;
using WinSpark.Domain.Interfaces.Automation;
using WinSpark.Domain.Interfaces.Engines;
using WinSpark.Domain.Models;
using WinSpark.Infrastructure.Native;

namespace WinSpark.Infrastructure.Engines;

public sealed class UiAutomationInteractionEngine : IUiAutomationInteractionEngine
{
    private readonly IAutomationThreadManager _staManager;
    private readonly ILogger<UiAutomationInteractionEngine> _logger;

    public UiAutomationInteractionEngine(IAutomationThreadManager staManager, ILogger<UiAutomationInteractionEngine> logger)
    {
        _staManager = staManager;
        _logger = logger;
    }

    public Task<UiControlInfo?> FindControlAsync(ControlLocator locator, CancellationToken cancellationToken = default)
        => _staManager.InvokeAsync(() => FindControlInternal(locator, cancellationToken), cancellationToken);

    public async Task<string?> ReadControlValueAsync(ControlLocator locator, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return null;
        return TryGetValue(element) ?? SafeGet(() => element.Current.Name);
    }

    public async Task<bool> FocusControlAsync(ControlLocator locator, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;
        try { element.SetFocus(); return true; } catch { return false; }
    }

    public async Task<bool> SetControlTextAsync(ControlLocator locator, string text, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;

        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern valuePattern)
            {
                valuePattern.SetValue(text);
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SetControlText via ValuePattern failed");
        }

        return false;
    }

    public async Task<bool> ClickButtonAsync(ControlLocator locator, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;

        try
        {
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) && pattern is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ClickButton failed");
        }

        return false;
    }

    public async Task<bool> InvokeMenuAsync(ControlLocator locator, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;

        try
        {
            if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern) && pattern is ExpandCollapsePattern expand)
            {
                expand.Expand();
                return true;
            }

            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invokePattern) && invokePattern is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "InvokeMenu failed");
        }

        return false;
    }

    public async Task<bool> SelectListItemAsync(ControlLocator locator, string itemName, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;

        try
        {
            if (element.TryGetCurrentPattern(SelectionPattern.Pattern, out var pattern) && pattern is SelectionPattern selection)
            {
                var item = element.FindFirst(TreeScope.Descendants,
                    new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                        new PropertyCondition(AutomationElement.NameProperty, itemName)));
                if (item is null) return false;
                if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var itemPattern) && itemPattern is SelectionItemPattern selectItem)
                {
                    selectItem.Select();
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SelectListItem failed");
        }

        return false;
    }

    public async Task<bool> SelectTabAsync(ControlLocator locator, string tabName, CancellationToken cancellationToken = default)
    {
        var element = await FindElementAsync(locator, cancellationToken).ConfigureAwait(false);
        if (element is null) return false;

        try
        {
            var tab = element.FindFirst(TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                    new PropertyCondition(AutomationElement.NameProperty, tabName)));
            if (tab is null) return false;

            if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) && pattern is SelectionItemPattern selectItem)
            {
                selectItem.Select();
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SelectTab failed");
        }

        return false;
    }

    public Task<bool> SendKeyboardInputAsync(long windowHandle, string keys, CancellationToken cancellationToken = default)
        => _staManager.InvokeAsync(() =>
        {
            var handle = new IntPtr(windowHandle);
            WindowActionNativeMethods.SetForegroundWindow(handle);

            var inputs = new List<WindowActionNativeMethods.INPUT>();
            foreach (var ch in keys)
            {
                inputs.Add(CreateUnicodeInput(ch, keyUp: false));
                inputs.Add(CreateUnicodeInput(ch, keyUp: true));
            }

            return WindowActionNativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
        }, cancellationToken);

    public Task<bool> SendMouseClickAsync(long windowHandle, int x, int y, CancellationToken cancellationToken = default)
        => _staManager.InvokeAsync(() =>
        {
            var handle = new IntPtr(windowHandle);
            WindowActionNativeMethods.SetForegroundWindow(handle);

            var inputs = new[]
            {
                new WindowActionNativeMethods.INPUT
                {
                    Type = WindowActionNativeMethods.INPUT_MOUSE,
                    Data = new WindowActionNativeMethods.InputUnion
                    {
                        Mouse = new WindowActionNativeMethods.MOUSEINPUT
                        {
                            dx = x * 65535 / GetPrimaryScreenWidth(),
                            dy = y * 65535 / GetPrimaryScreenHeight(),
                            dwFlags = WindowActionNativeMethods.MOUSEEVENTF_ABSOLUTE | WindowActionNativeMethods.MOUSEEVENTF_MOVE
                        }
                    }
                },
                new WindowActionNativeMethods.INPUT
                {
                    Type = WindowActionNativeMethods.INPUT_MOUSE,
                    Data = new WindowActionNativeMethods.InputUnion
                    {
                        Mouse = new WindowActionNativeMethods.MOUSEINPUT { dwFlags = WindowActionNativeMethods.MOUSEEVENTF_LEFTDOWN }
                    }
                },
                new WindowActionNativeMethods.INPUT
                {
                    Type = WindowActionNativeMethods.INPUT_MOUSE,
                    Data = new WindowActionNativeMethods.InputUnion
                    {
                        Mouse = new WindowActionNativeMethods.MOUSEINPUT { dwFlags = WindowActionNativeMethods.MOUSEEVENTF_LEFTUP }
                    }
                }
            };

            return WindowActionNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<WindowActionNativeMethods.INPUT>()) > 0;
        }, cancellationToken);

    private UiControlInfo? FindControlInternal(ControlLocator locator, CancellationToken cancellationToken)
    {
        var element = FindElementSync(locator);
        if (element is null) return null;
        return MapElement(element, 0, cancellationToken);
    }

    private async Task<AutomationElement?> FindElementAsync(ControlLocator locator, CancellationToken cancellationToken)
        => await _staManager.InvokeAsync(() => FindElementSync(locator), cancellationToken).ConfigureAwait(false);

    private static AutomationElement? FindElementSync(ControlLocator locator)
    {
        var root = AutomationElement.FromHandle(new IntPtr(locator.WindowHandle));
        if (root is null) return null;

        var conditions = new List<AutomationCondition>();
        if (!string.IsNullOrWhiteSpace(locator.AutomationId))
            conditions.Add(new PropertyCondition(AutomationElement.AutomationIdProperty, locator.AutomationId));
        if (!string.IsNullOrWhiteSpace(locator.Name))
            conditions.Add(new PropertyCondition(AutomationElement.NameProperty, locator.Name));
        if (!string.IsNullOrWhiteSpace(locator.ClassName))
            conditions.Add(new PropertyCondition(AutomationElement.ClassNameProperty, locator.ClassName));
        if (locator.ControlType.HasValue)
            conditions.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, MapControlType(locator.ControlType.Value)));

        if (conditions.Count == 0)
            return root;

        var condition = conditions.Count == 1 ? conditions[0] : new AndCondition(conditions.ToArray());
        var found = root.FindFirst(TreeScope.Descendants, condition);
        if (found is not null) return found;

        if (locator.Index.HasValue)
        {
            var all = root.FindAll(TreeScope.Descendants, condition);
            if (locator.Index.Value < all.Count)
                return all[locator.Index.Value];
        }

        return null;
    }

    private static UiControlInfo MapElement(AutomationElement element, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var children = new List<UiControlInfo>();
        if (depth < 3)
        {
            foreach (AutomationElement child in element.FindAll(TreeScope.Children, AutomationCondition.TrueCondition))
                children.Add(MapElement(child, depth + 1, cancellationToken));
        }

        return new UiControlInfo
        {
            Name = SafeGet(() => element.Current.Name) ?? string.Empty,
            AutomationId = SafeGet(() => element.Current.AutomationId) ?? string.Empty,
            ClassName = SafeGet(() => element.Current.ClassName) ?? string.Empty,
            ControlType = MapControlType(element.Current.ControlType),
            Value = TryGetValue(element),
            IsEnabled = SafeGetBool(() => element.Current.IsEnabled),
            Children = children
        };
    }

    private static string? TryGetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var p) && p is ValuePattern vp)
                return vp.Current.Value;
        }
        catch { }
        return null;
    }

    private static T? SafeGet<T>(Func<T> getter)
    {
        try { return getter(); } catch { return default; }
    }

    private static bool SafeGetBool(Func<bool> getter)
    {
        try { return getter(); } catch { return false; }
    }

    private static int GetPrimaryScreenWidth() => WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CXSCREEN);
    private static int GetPrimaryScreenHeight() => WindowActionNativeMethods.GetSystemMetrics(WindowActionNativeMethods.SM_CYSCREEN);

    private static ControlType MapControlType(ControlTypeKind kind) => kind switch
    {
        ControlTypeKind.Button => ControlType.Button,
        ControlTypeKind.TextBox => ControlType.Edit,
        ControlTypeKind.List => ControlType.List,
        ControlTypeKind.Menu => ControlType.Menu,
        ControlTypeKind.Tree => ControlType.Tree,
        ControlTypeKind.Tab => ControlType.Tab,
        _ => ControlType.Custom
    };

    private static ControlTypeKind MapControlType(ControlType controlType)
    {
        if (controlType == ControlType.Button) return ControlTypeKind.Button;
        if (controlType == ControlType.Edit) return ControlTypeKind.TextBox;
        if (controlType == ControlType.List) return ControlTypeKind.List;
        if (controlType == ControlType.Menu) return ControlTypeKind.Menu;
        if (controlType == ControlType.Tree) return ControlTypeKind.Tree;
        if (controlType == ControlType.Tab) return ControlTypeKind.Tab;
        return ControlTypeKind.Other;
    }

    private static WindowActionNativeMethods.INPUT CreateUnicodeInput(char ch, bool keyUp)
    {
        return new WindowActionNativeMethods.INPUT
        {
            Type = WindowActionNativeMethods.INPUT_KEYBOARD,
            Data = new WindowActionNativeMethods.InputUnion
            {
                Keyboard = new WindowActionNativeMethods.KEYBDINPUT
                {
                    wScan = ch,
                    dwFlags = WindowActionNativeMethods.KEYEVENTF_UNICODE | (keyUp ? WindowActionNativeMethods.KEYEVENTF_KEYUP : 0)
                }
            }
        };
    }
}

#region Using directives
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAManagedCore;
using OpcUa = UAManagedCore.OpcUa;
using FTOptix.UI;
using FTOptix.HMIProject;
using FTOptix.NativeUI;
using FTOptix.Retentivity;
using FTOptix.CoreBase;
using FTOptix.Core;
using FTOptix.NetLogic;
using FTOptix.WebUI;
#endregion

public class RuntimeNetLogic1 : BaseNetLogic
{
    public override void Start()
    {
        // Run an immediate first scan before starting the periodic task
        UpdatePdfVariables();

        periodicTask = new PeriodicTask(UpdatePdfVariables, RefreshPeriodMs, LogicObject);
        periodicTask.Start();
    }

    public override void Stop()
    {
        periodicTask?.Dispose();
        periodicTask = null;
    }

    private void UpdatePdfVariables()
    {
        try
        {
            var targetNode = GetTargetNode();
            if (targetNode == null)
                return;

            var folderPath = GetFolderPath();
            if (folderPath == null)
            {
                RemoveAllManagedVariables(targetNode);
                return;
            }

            string[] pdfFiles;
            try
            {
                pdfFiles = Directory.GetFiles(folderPath, "*.pdf", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                Log.Error("RuntimeNetLogic1", $"Error reading PDFs from '{folderPath}': {ex.Message}");
                return;
            }

            // Build the desired state: fileName -> fullPath
            var desiredVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pdfPath in pdfFiles)
            {
                var fileName = Path.GetFileName(pdfPath);
                if (!string.IsNullOrEmpty(fileName))
                    desiredVariables[fileName] = pdfPath;
            }

            // Remove variables that no longer correspond to an existing PDF
            var toRemove = managedVariableNames
                .Where(name => !desiredVariables.ContainsKey(name))
                .ToList();

            foreach (var name in toRemove)
            {
                var variable = targetNode.GetVariable(name);
                if (variable != null)
                    targetNode.Remove(variable);
                managedVariableNames.Remove(name);
            }

            // Add or update variables for current PDFs
            foreach (var kvp in desiredVariables)
            {
                var variableName = kvp.Key;
                var variablePath = kvp.Value;

                var existingVariable = targetNode.GetVariable(variableName);
                if (existingVariable != null)
                {
                    // Update value only if it actually changed
                    if ((string)existingVariable.Value != variablePath)
                        existingVariable.Value = variablePath;
                }
                else
                {
                    var newVariable = InformationModel.MakeVariable(variableName, OpcUa.DataTypes.String);
                    newVariable.Value = variablePath;
                    targetNode.Add(newVariable);
                }

                managedVariableNames.Add(variableName);
            }
        }
        catch (Exception ex)
        {
            Log.Error("RuntimeNetLogic1", $"Unexpected error in UpdatePdfVariables: {ex.Message}");
        }
    }

    /// <summary>
    /// Resolves the target node where PDF variables are created,
    /// by reading the "pdfList" NodeId variable from the LogicObject.
    /// </summary>
    private IUANode GetTargetNode()
    {
        var pdfListVariable = LogicObject.GetVariable("pdfList");
        if (pdfListVariable == null)
        {
            Log.Warning("RuntimeNetLogic1", "Variable 'pdfList' not found on LogicObject.");
            return null;
        }

        var nodeId = (NodeId)pdfListVariable.Value;
        if (nodeId == null || nodeId == NodeId.Empty)
        {
            Log.Warning("RuntimeNetLogic1", "Variable 'pdfList' is empty or not set.");
            return null;
        }

        var targetNode = InformationModel.Get(nodeId);
        if (targetNode == null)
        {
            Log.Warning("RuntimeNetLogic1", $"Node with NodeId '{nodeId}' not found in InformationModel.");
            return null;
        }

        return targetNode;
    }

    /// <summary>
    /// Reads the "uri" variable from the LogicObject and resolves it to an absolute folder path.
    /// Returns null if the path is invalid or the folder does not exist.
    /// </summary>
    private string GetFolderPath()
    {
        var uriVariable = LogicObject.GetVariable("uri");
        if (uriVariable == null)
        {
            Log.Warning("RuntimeNetLogic1", "Variable 'uri' not found on LogicObject.");
            return null;
        }

        var uriValue = uriVariable.Value?.Value as string;
        if (string.IsNullOrWhiteSpace(uriValue))
            return null;

        // Resolve FTOptix ResourceUri placeholders (e.g. %PROJECTDIR%, %APPLICATIONDIR%)
        string resolvedPath;
        try
        {
            resolvedPath = new ResourceUri(uriValue).Uri;
        }
        catch
        {
            // Fallback: treat as plain path if ResourceUri parsing fails
            resolvedPath = uriValue;
        }

        if (string.IsNullOrWhiteSpace(resolvedPath) || !Directory.Exists(resolvedPath))
        {
            Log.Warning("RuntimeNetLogic1", $"URI '{uriValue}' does not resolve to an existing folder (resolved: '{resolvedPath}').");
            return null;
        }

        return resolvedPath;
    }

    private void RemoveAllManagedVariables(IUANode owner)
    {
        foreach (var name in managedVariableNames)
        {
            var variable = owner.GetVariable(name);
            if (variable != null)
                owner.Remove(variable);
        }
        managedVariableNames.Clear();
    }

    private PeriodicTask periodicTask;
    private readonly HashSet<string> managedVariableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private const int RefreshPeriodMs = 5000;
}

using System.Collections.Generic;
using UnityEngine;

public class Team_HUD : MonoBehaviour
{
    [Tooltip("Parent the rows are spawned in. Give it a Layout Group so they stack.")]
    [SerializeField] private RectTransform container;
    [Tooltip("Row prefab with a Team_HUD_Row component on its root.")]
    [SerializeField] private Team_HUD_Row rowPrefab;
    [Tooltip("Delete any rows left in the container from the editor (preview rows) on start.")]
    [SerializeField] private bool clearContainerOnStart = true;

    private readonly Dictionary<Player_Network, Team_HUD_Row> rows = new Dictionary<Player_Network, Team_HUD_Row>();

    private void Awake()
    {
        // Only removes preview ROWS, never other UI that shares the container.
        if (clearContainerOnStart && container != null)
            foreach (Team_HUD_Row preview in container.GetComponentsInChildren<Team_HUD_Row>(true))
                Destroy(preview.gameObject);
    }

    private void OnEnable()
    {
        if (rowPrefab == null || container == null)
        {
            Debug.LogError("Team_HUD: assign the Container (with a Layout Group) and the Row Prefab (with Team_HUD_Row).", this);
            return;
        }

        Player_Network.OnPlayerAdded += AddRow;
        Player_Network.OnPlayerRemoved += RemoveRow;
        Player_Network.OnLocalPlayerReady += HandleLocalReady;
        Player_Network.OnAnyPlayerDied += HandleAnyDied;
        Player_Spectator.OnSpectateChanged += HandleSpectateChanged;

        foreach (Player_Network p in Player_Network.All) AddRow(p);
    }

    private void OnDisable()
    {
        Player_Network.OnPlayerAdded -= AddRow;
        Player_Network.OnPlayerRemoved -= RemoveRow;
        Player_Network.OnLocalPlayerReady -= HandleLocalReady;
        Player_Network.OnAnyPlayerDied -= HandleAnyDied;
        Player_Spectator.OnSpectateChanged -= HandleSpectateChanged;

        foreach (Player_Network p in new List<Player_Network>(rows.Keys)) RemoveRow(p);
    }

    // ------------------------------------------------------------------ rows

    private void AddRow(Player_Network player)
    {
        if (player == null || rows.ContainsKey(player)) return;

        Team_HUD_Row row = Instantiate(rowPrefab, container, false);
        row.name = $"Row_{player.DisplayName}";
        row.Bind(player);
        rows.Add(player, row);

        SortRows();
    }

    private void RemoveRow(Player_Network player)
    {
        if (player == null || !rows.TryGetValue(player, out Team_HUD_Row row)) return;

        rows.Remove(player);
        if (row != null)
        {
            row.Unbind();
            Destroy(row.gameObject);
        }
    }

    private void HandleLocalReady(Player_Network _)
    {
        RefreshAll(); // "(You)" suffix
        SortRows();
    }

    private void HandleAnyDied(Player_Network _) => RefreshAll();
    private void HandleSpectateChanged(Player_Network _) => RefreshAll();

    private void RefreshAll()
    {
        foreach (Team_HUD_Row row in rows.Values)
            if (row != null) row.Refresh();
    }

    /// <summary>Local player first, then join order.</summary>
    private void SortRows()
    {
        int index = 0;
        if (Player_Network.Local != null && rows.TryGetValue(Player_Network.Local, out Team_HUD_Row local) && local != null)
            local.transform.SetSiblingIndex(index++);

        foreach (Player_Network p in Player_Network.All)
            if (p != Player_Network.Local && rows.TryGetValue(p, out Team_HUD_Row r) && r != null)
                r.transform.SetSiblingIndex(index++);
    }
}

defmodule Grimoire.Mtg do
  @moduledoc """
  MTG ruleset, banlist, and simulation-support context.

  This context owns persistence and adapters around MTG rules data. Pure game
  engine modules consume immutable snapshots and stay outside Repo access.
  """

  import Ecto.Query, warn: false

  alias Ecto.Multi
  alias Grimoire.Catalog.OracleCard
  alias Grimoire.Mtg.{BanlistEntry, BanlistSnapshot, RuleEntry, Ruleset, RulesetParser}
  alias Grimoire.Repo

  @doc """
  Ingests a Magic rules source from a local file path.
  """
  def ingest_ruleset_from_file(path, attrs \\ []) when is_binary(path) do
    with {:ok, body} <- File.read(path) do
      attrs
      |> Enum.into(%{})
      |> Map.merge(%{source_kind: "file", source_uri: path})
      |> ingest_ruleset_body(body)
    end
  end

  @doc """
  Ingests a Magic rules source from an HTTP URL.
  """
  def ingest_ruleset_from_url(url, attrs \\ []) when is_binary(url) do
    case Req.get(url) do
      {:ok, %{status: status, body: body}} when status in 200..299 ->
        attrs
        |> Enum.into(%{})
        |> Map.merge(%{source_kind: "url", source_uri: url})
        |> ingest_ruleset_body(body)

      {:ok, %{status: status}} ->
        {:error, {:http_status, status}}

      {:error, reason} ->
        {:error, reason}
    end
  end

  @doc """
  Ingests ruleset source text with explicit provenance attributes.
  """
  def ingest_ruleset_body(attrs, body) when is_map(attrs) and is_binary(body) do
    case RulesetParser.parse(body) do
      {:ok, entries} -> insert_completed_ruleset(attrs, body, entries)
      {:error, reason} -> insert_failed_ruleset(attrs, body, reason)
    end
  end

  @doc """
  Lists structural entries for a ruleset in source order.
  """
  def list_rule_entries(%Ruleset{id: ruleset_id}) do
    RuleEntry
    |> where([entry], entry.ruleset_id == ^ruleset_id)
    |> order_by([entry], asc: entry.order_index)
    |> Repo.all()
  end

  @doc """
  Returns the latest completed ruleset, if present.
  """
  def latest_ruleset do
    Ruleset
    |> where([ruleset], ruleset.status == "completed")
    |> order_by([ruleset], desc: ruleset.ingested_at, desc: ruleset.inserted_at)
    |> limit(1)
    |> Repo.one()
  end

  @doc """
  Ingests a versioned banlist snapshot from explicit entries.
  """
  def ingest_banlist_snapshot(attrs, entries) when is_list(entries) do
    attrs = Enum.into(attrs, %{})
    now = now()
    digest_source = banlist_digest_source(attrs, entries)
    source_sha256 = sha256(digest_source)

    snapshot_attrs =
      attrs
      |> stringify_keys()
      |> Map.merge(%{
        "source_sha256" => source_sha256,
        "status" => "completed",
        "ingested_at" => now
      })
      |> Map.put_new("source_kind", "manual")
      |> Map.put_new("source_uri", "manual")
      |> Map.put_new("source_version", source_sha256)

    Multi.new()
    |> Multi.insert(:snapshot, BanlistSnapshot.changeset(%BanlistSnapshot{}, snapshot_attrs))
    |> Multi.run(:entries, fn repo, %{snapshot: snapshot} ->
      insert_banlist_entries(repo, snapshot, entries)
    end)
    |> Multi.update(:snapshot_with_counts, fn %{snapshot: snapshot, entries: inserted_entries} ->
      unresolved_count =
        Enum.count(inserted_entries, &(&1.resolution_status in ["unresolved", "ambiguous"]))

      BanlistSnapshot.changeset(snapshot, %{
        entry_count: length(inserted_entries),
        unresolved_entry_count: unresolved_count
      })
    end)
    |> Repo.transaction()
    |> case do
      {:ok, %{snapshot_with_counts: snapshot}} -> {:ok, Repo.preload(snapshot, :entries)}
      {:error, _step, reason, _changes} -> {:error, reason}
    end
  end

  defp insert_banlist_entries(repo, %BanlistSnapshot{} = snapshot, entries) do
    entries
    |> Enum.reduce_while({:ok, []}, fn entry_attrs, {:ok, inserted_entries} ->
      case insert_banlist_entry(repo, snapshot, entry_attrs) do
        {:ok, entry} -> {:cont, {:ok, [entry | inserted_entries]}}
        {:error, changeset} -> {:halt, {:error, changeset}}
      end
    end)
    |> case do
      {:ok, inserted_entries} -> {:ok, Enum.reverse(inserted_entries)}
      {:error, changeset} -> {:error, changeset}
    end
  end

  defp insert_banlist_entry(repo, %BanlistSnapshot{} = snapshot, entry_attrs) do
    attrs =
      entry_attrs
      |> build_banlist_entry_attrs(snapshot)
      |> stringify_keys()

    %BanlistEntry{}
    |> BanlistEntry.changeset(attrs)
    |> repo.insert()
  end

  @doc """
  Lists entries for a banlist snapshot in source-name order.
  """
  def list_banlist_entries(%BanlistSnapshot{id: snapshot_id}) do
    BanlistEntry
    |> where([entry], entry.banlist_snapshot_id == ^snapshot_id)
    |> order_by([entry], asc: entry.normalized_name, asc: entry.source_name)
    |> Repo.all()
  end

  @doc """
  Returns the latest completed banlist snapshot for a format, if present.
  """
  def latest_banlist_snapshot(format) when is_binary(format) do
    BanlistSnapshot
    |> where([snapshot], snapshot.format == ^format and snapshot.status == "completed")
    |> order_by([snapshot], desc_nulls_last: snapshot.effective_date, desc: snapshot.ingested_at)
    |> limit(1)
    |> Repo.one()
  end

  defp insert_completed_ruleset(attrs, body, entries) do
    now = now()
    source_sha256 = sha256(body)

    ruleset_attrs =
      attrs
      |> stringify_keys()
      |> Map.merge(%{
        "source_sha256" => source_sha256,
        "parser_version" => RulesetParser.version(),
        "status" => "completed",
        "rule_count" => length(entries),
        "heading_count" => Enum.count(entries, &is_binary(&1.title)),
        "ingested_at" => now
      })
      |> Map.put_new("rules_version", source_sha256)

    Multi.new()
    |> Multi.insert(:ruleset, Ruleset.changeset(%Ruleset{}, ruleset_attrs))
    |> Multi.run(:entries, fn repo, %{ruleset: ruleset} ->
      rule_entries =
        Enum.map(entries, fn entry ->
          entry
          |> Map.put(:ruleset_id, ruleset.id)
          |> Map.put(:inserted_at, now)
          |> Map.put(:updated_at, now)
        end)

      {count, rows} = repo.insert_all(RuleEntry, rule_entries, returning: true)

      {:ok, %{count: count, rows: rows}}
    end)
    |> Repo.transaction()
    |> case do
      {:ok, %{ruleset: ruleset}} -> {:ok, ruleset}
      {:error, _step, reason, _changes} -> {:error, reason}
    end
  end

  defp insert_failed_ruleset(attrs, body, reason) do
    source_sha256 = sha256(body)

    ruleset_attrs =
      attrs
      |> stringify_keys()
      |> Map.merge(%{
        "source_sha256" => source_sha256,
        "parser_version" => RulesetParser.version(),
        "status" => "failed",
        "rule_count" => 0,
        "heading_count" => 0,
        "error_summary" => to_string(reason),
        "ingested_at" => now()
      })
      |> Map.put_new("rules_version", source_sha256)

    %Ruleset{}
    |> Ruleset.changeset(ruleset_attrs)
    |> Repo.insert()
    |> case do
      {:ok, _ruleset} -> {:error, reason}
      {:error, changeset} -> {:error, changeset}
    end
  end

  defp build_banlist_entry_attrs(entry_attrs, %BanlistSnapshot{} = snapshot) do
    entry_attrs = Enum.into(entry_attrs, %{})
    source_name = Map.get(entry_attrs, :source_name) || Map.fetch!(entry_attrs, "source_name")
    normalized_name = normalize_card_name(source_name)
    restriction_kind = attr_value(entry_attrs, :restriction_kind, "banned")
    resolution = resolve_banlist_entry(restriction_kind, normalized_name)

    %{
      banlist_snapshot_id: snapshot.id,
      format: snapshot.format,
      source_name: source_name,
      normalized_name: normalized_name,
      restriction_kind: restriction_kind,
      condition_text: attr_value(entry_attrs, :condition_text, nil),
      category: attr_value(entry_attrs, :category, nil),
      oracle_card_id: resolution.oracle_card_id,
      resolution_status: resolution.status,
      resolution_notes: resolution.notes
    }
  end

  defp attr_value(attrs, key, default) do
    Map.get(attrs, key) || Map.get(attrs, Atom.to_string(key), default)
  end

  defp banlist_digest_source(attrs, entries) do
    Jason.encode!(%{
      source_version: attr_value(attrs, :source_version, ""),
      effective_date: attrs |> attr_value(:effective_date, nil) |> date_string(),
      source_body: attr_value(attrs, :source_body, nil),
      entries: entries
    })
  end

  defp date_string(%Date{} = date), do: Date.to_iso8601(date)
  defp date_string(value) when is_binary(value), do: value
  defp date_string(_value), do: nil

  defp resolve_banlist_entry("category", _normalized_name) do
    %{
      status: "category",
      oracle_card_id: nil,
      notes: "Category entry does not resolve to one card."
    }
  end

  defp resolve_banlist_entry(_restriction_kind, normalized_name) do
    matches =
      OracleCard
      |> where([card], card.game == "mtg" and card.provider == "scryfall")
      |> where([card], fragment("lower(?)", card.name) == ^normalized_name)
      |> Repo.all()

    case matches do
      [%OracleCard{id: oracle_card_id}] ->
        %{status: "resolved", oracle_card_id: oracle_card_id, notes: nil}

      [] ->
        %{status: "unresolved", oracle_card_id: nil, notes: "No local Oracle card matched."}

      _matches ->
        %{status: "ambiguous", oracle_card_id: nil, notes: "Multiple local Oracle cards matched."}
    end
  end

  defp normalize_card_name(name) do
    name
    |> to_string()
    |> String.trim()
    |> String.downcase()
    |> String.replace(~r/\s+/u, " ")
  end

  defp stringify_keys(map) do
    Map.new(map, fn
      {key, value} when is_atom(key) -> {Atom.to_string(key), value}
      {key, value} -> {key, value}
    end)
  end

  defp now, do: DateTime.utc_now() |> DateTime.truncate(:second)

  defp sha256(value) do
    :crypto.hash(:sha256, value)
    |> Base.encode16(case: :lower)
  end
end

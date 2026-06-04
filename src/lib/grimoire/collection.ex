defmodule Grimoire.Collection do
  @moduledoc """
  The Collection context.
  """

  import Ecto.Query, warn: false

  alias Decimal, as: D
  alias Grimoire.Accounts.Scope
  alias Grimoire.Analytics
  alias Grimoire.Catalog
  alias Grimoire.Catalog.Print, as: CatalogPrint
  alias Grimoire.Collection.{Card, CardSummary, Stats, Valuation}
  alias Grimoire.Repo

  @group_fields [
    :game,
    :name,
    :set_code,
    :collector_number,
    :catalog_print_id,
    :finish,
    :condition,
    :notes
  ]

  @doc """
  Subscribes to scoped notifications about collection changes.

  Broadcasts `:changed` whenever any grouped collection summary should be refreshed.
  """
  def subscribe_cards(%Scope{} = scope) do
    key = scope.user.id

    Phoenix.PubSub.subscribe(Grimoire.PubSub, "user:#{key}:cards")
  end

  defp broadcast_cards_changed(%Scope{} = scope) do
    key = scope.user.id

    Phoenix.PubSub.broadcast(Grimoire.PubSub, "user:#{key}:cards", :changed)
  end

  @doc """
  Returns grouped collection summaries for the authenticated user.
  """
  def list_cards(%Scope{} = scope) do
    list_cards(scope, [])
  end

  def list_cards(%Scope{} = scope, opts) do
    scope
    |> grouped_card_summaries()
    |> sort_grouped_card_summaries(Keyword.get(opts, :sort))
  end

  @doc """
  Returns aggregated collection metrics derived from grouped collection summaries.
  """
  def collection_stats(%Scope{} = scope) do
    scope
    |> grouped_card_summaries()
    |> collection_stats_from_summaries()
  end

  @doc """
  Aggregates collection metrics from preloaded grouped collection summaries.
  """
  def collection_stats_from_summaries(summaries) when is_list(summaries) do
    Enum.reduce(summaries, %Stats{unique_cards: length(summaries)}, fn summary, stats ->
      %Stats{
        total_value_usd: add_decimal(stats.total_value_usd, summary.estimated_value_usd),
        total_copies: stats.total_copies + summary.copy_count,
        unique_cards: stats.unique_cards,
        priced_groups: increment_status(stats.priced_groups, summary.valuation_status, :priced),
        missing_finish_groups:
          increment_status(
            stats.missing_finish_groups,
            summary.valuation_status,
            :missing_finish
          ),
        missing_price_groups:
          increment_status(stats.missing_price_groups, summary.valuation_status, :missing_price)
      }
    end)
  end

  @doc """
  Gets a single grouped collection summary by representative card UUID.
  """
  def get_card!(%Scope{} = scope, id) do
    card = get_card_copy!(scope, id)

    card
    |> grouped_summary_for(scope)
    |> with_requested_summary_id(card.id)
  end

  @doc """
  Creates one or more identical owned copies and returns the grouped summary.
  """
  def create_card(%Scope{} = scope, attrs) do
    changeset = card_changeset(%Card{}, attrs, scope)

    with {:ok, %Card{} = draft} <- apply_card_action(changeset, :insert),
         {:ok, representative_id} <- insert_card_copies(draft) do
      summary = get_card!(scope, representative_id)
      capture_snapshot_after_write(scope, :collection_create)
      broadcast_cards_changed(scope)
      {:ok, summary}
    else
      {:error, %Ecto.Changeset{} = changeset} -> {:error, changeset}
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Updates an existing grouped collection summary.
  """
  def update_card(%Scope{} = scope, %CardSummary{} = summary, attrs) do
    true = summary.user_id == scope.user.id

    rows = grouped_card_rows(scope, summary)
    prototype = summary_to_card(summary)
    changeset = card_changeset(prototype, attrs, scope)

    with {:ok, %Card{} = draft} <- apply_card_action(changeset, :update),
         {:ok, representative_id} <- replace_group_rows(rows, draft, summary.id) do
      summary = get_card!(scope, representative_id)
      capture_snapshot_after_write(scope, :collection_update)
      broadcast_cards_changed(scope)
      {:ok, summary}
    else
      {:error, %Ecto.Changeset{} = changeset} -> {:error, changeset}
      {:error, reason} -> {:error, reason}
    end
  end

  def update_card(%Scope{} = scope, %Card{} = card, attrs) do
    card
    |> grouped_summary_for(scope)
    |> then(&update_card(scope, &1, attrs))
  end

  @doc """
  Deletes every copy represented by the grouped collection summary.
  """
  def delete_card(%Scope{} = scope, %CardSummary{} = summary) do
    true = summary.user_id == scope.user.id

    rows = grouped_card_rows(scope, summary)
    ids = Enum.map(rows, & &1.id)

    {count, _} =
      from(card in Card, where: card.id in ^ids and card.user_id == ^scope.user.id)
      |> Repo.delete_all()

    if count > 0 do
      capture_snapshot_after_write(scope, :collection_delete)
      broadcast_cards_changed(scope)
      {:ok, summary}
    else
      {:error, :not_found}
    end
  end

  def delete_card(%Scope{} = scope, %Card{} = card) do
    card
    |> grouped_summary_for(scope)
    |> then(&delete_card(scope, &1))
  end

  @doc """
  Returns an `%Ecto.Changeset{}` for tracking card changes.
  """
  def change_card(scope, card_or_summary, attrs \\ %{})

  def change_card(%Scope{} = scope, %CardSummary{} = summary, attrs) do
    true = summary.user_id == scope.user.id

    summary
    |> summary_to_card()
    |> card_changeset(attrs, scope)
  end

  def change_card(%Scope{} = scope, %Card{} = card, attrs) do
    true = card.user_id == scope.user.id or is_nil(card.user_id)

    card_changeset(card, attrs, scope)
  end

  defp insert_card_copies(%Card{} = draft) do
    quantity = max(draft.quantity || 1, 1)
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    rows =
      for index <- 1..quantity do
        id = Ecto.UUID.generate()

        %{
          id: id,
          game: draft.game,
          name: draft.name,
          set_code: draft.set_code,
          collector_number: draft.collector_number,
          quantity: 1,
          finish: draft.finish,
          condition: draft.condition,
          notes: draft.notes,
          catalog_print_id: draft.catalog_print_id,
          user_id: draft.user_id,
          inserted_at: now,
          updated_at: now,
          index: index
        }
      end

    Repo.transaction(fn ->
      {count, _rows} =
        Repo.insert_all(
          Card,
          Enum.map(rows, &Map.delete(&1, :index))
        )

      if count == quantity do
        rows
        |> Enum.map(& &1.id)
        |> Enum.min()
      else
        Repo.rollback(:insert_failed)
      end
    end)
  end

  defp replace_group_rows(rows, %Card{} = draft, preferred_id) when rows != [] do
    rows = Enum.sort_by(rows, &{&1.inserted_at, &1.id})
    target_count = max(draft.quantity || 1, 1)
    now = DateTime.utc_now() |> DateTime.truncate(:second)
    keep_rows = rows_to_keep(rows, target_count, preferred_id)
    keep_row_ids = MapSet.new(Enum.map(keep_rows, & &1.id))
    delete_rows = Enum.reject(rows, &MapSet.member?(keep_row_ids, &1.id))
    additional_count = max(target_count - length(rows), 0)
    update_attrs = persisted_copy_attrs(draft, now)

    Repo.transaction(fn ->
      keep_ids = Enum.map(keep_rows, & &1.id)

      if keep_ids != [] do
        from(card in Card, where: card.id in ^keep_ids)
        |> Repo.update_all(set: Keyword.put(update_attrs, :updated_at, now))
      end

      if delete_rows != [] do
        delete_ids = Enum.map(delete_rows, & &1.id)

        from(card in Card, where: card.id in ^delete_ids)
        |> Repo.delete_all()
      end

      inserted_ids =
        if additional_count > 0 do
          insert_additional_copies(additional_count, draft, now)
        else
          []
        end

      preferred_representative_id =
        if preferred_id in keep_ids, do: preferred_id, else: List.first(keep_ids ++ inserted_ids)

      preferred_representative_id || Repo.rollback(:missing_group_rows)
    end)
  end

  defp replace_group_rows([], _draft, _preferred_id), do: {:error, :not_found}

  defp rows_to_keep(rows, target_count, preferred_id) do
    preferred_row = Enum.find(rows, &(&1.id == preferred_id))

    cond do
      is_nil(preferred_row) ->
        Enum.take(rows, min(length(rows), target_count))

      target_count <= 1 ->
        [preferred_row]

      true ->
        rows
        |> Enum.reject(&(&1.id == preferred_id))
        |> Enum.take(target_count - 1)
        |> Kernel.++([preferred_row])
        |> Enum.sort_by(&{&1.inserted_at, &1.id})
    end
  end

  defp insert_additional_copies(count, %Card{} = draft, now) do
    rows =
      for _ <- 1..count do
        persisted_copy_map(draft, now)
      end

    {inserted_count, _} = Repo.insert_all(Card, rows)

    if inserted_count == count do
      Enum.map(rows, & &1.id)
    else
      Repo.rollback(:insert_failed)
    end
  end

  defp persisted_copy_attrs(%Card{} = card, now) do
    [
      game: card.game,
      name: card.name,
      set_code: card.set_code,
      collector_number: card.collector_number,
      quantity: 1,
      finish: card.finish,
      condition: card.condition,
      notes: card.notes,
      catalog_print_id: card.catalog_print_id,
      user_id: card.user_id,
      updated_at: now
    ]
  end

  defp persisted_copy_map(%Card{} = card, now) do
    persisted_copy_attrs(card, now)
    |> Enum.into(%{})
    |> Map.merge(%{
      id: Ecto.UUID.generate(),
      inserted_at: now
    })
  end

  defp grouped_cards_query(%Scope{} = scope) do
    from(card in Card,
      where: card.user_id == ^scope.user.id,
      group_by: [
        card.user_id,
        card.game,
        card.name,
        card.set_code,
        card.collector_number,
        card.catalog_print_id,
        card.finish,
        card.condition,
        card.notes
      ],
      order_by: [
        asc: fragment("lower(?)", card.name),
        asc: card.set_code,
        asc: card.collector_number,
        asc: card.finish,
        asc: card.condition,
        asc_nulls_last: card.notes
      ],
      select: %CardSummary{
        id: type(fragment("MIN((?)::text)", card.id), :binary_id),
        user_id: card.user_id,
        game: card.game,
        name: card.name,
        set_code: card.set_code,
        collector_number: card.collector_number,
        catalog_print_id: card.catalog_print_id,
        finish: card.finish,
        condition: card.condition,
        notes: card.notes,
        copy_count: count(card.id),
        quantity: count(card.id),
        updated_at: max(card.updated_at),
        inserted_at: min(card.inserted_at)
      }
    )
  end

  defp grouped_card_summaries(%Scope{} = scope) do
    scope
    |> grouped_cards_query()
    |> Repo.all()
    |> attach_catalog_prints_and_valuation()
  end

  defp sort_grouped_card_summaries(summaries, :value_desc) do
    Enum.sort(summaries, &value_desc_before?/2)
  end

  defp sort_grouped_card_summaries(summaries, _sort), do: summaries

  defp grouped_summary_for(%Card{} = card, %Scope{} = scope) do
    summary =
      scope
      |> grouped_summary_query(card)
      |> Repo.one!()

    [summary]
    |> attach_catalog_prints_and_valuation()
    |> List.first()
  end

  defp grouped_summary_query(%Scope{} = scope, record) do
    scope
    |> grouped_cards_query()
    |> filter_group(record)
  end

  defp grouped_card_rows(%Scope{} = scope, record) do
    scope
    |> grouped_rows_query(record)
    |> Repo.all()
  end

  defp grouped_rows_query(%Scope{} = scope, record) do
    from(card in Card,
      where: card.user_id == ^scope.user.id,
      order_by: [asc: card.inserted_at, asc: card.id]
    )
    |> filter_group(record)
  end

  defp filter_group(query, record) do
    Enum.reduce(@group_fields, query, fn field, acc ->
      value = Map.get(record, field)

      if is_nil(value) do
        where(acc, [card], is_nil(field(card, ^field)))
      else
        where(acc, [card], field(card, ^field) == ^value)
      end
    end)
  end

  defp attach_catalog_prints_and_valuation([]), do: []

  defp attach_catalog_prints_and_valuation(summaries) do
    catalog_prints_by_id =
      summaries
      |> Enum.map(& &1.catalog_print_id)
      |> Enum.reject(&is_nil/1)
      |> load_catalog_prints_by_id()

    Enum.map(summaries, fn %CardSummary{} = summary ->
      catalog_print = Map.get(catalog_prints_by_id, summary.catalog_print_id)

      valuation =
        Valuation.valuation(summary.copy_count, summary.finish, summary.condition, catalog_print)

      %CardSummary{
        summary
        | catalog_print: catalog_print,
          unit_price_usd: valuation.unit_price_usd,
          estimated_value_usd: valuation.estimated_value_usd,
          valuation_status: valuation.valuation_status
      }
    end)
  end

  defp load_catalog_prints_by_id([]), do: %{}

  defp load_catalog_prints_by_id(ids) do
    from(print in CatalogPrint, where: print.id in ^Enum.uniq(ids))
    |> Repo.all()
    |> Map.new(&{&1.id, &1})
  end

  defp summary_to_card(%CardSummary{} = summary) do
    %Card{
      id: summary.id,
      user_id: summary.user_id,
      game: summary.game,
      name: summary.name,
      set_code: summary.set_code,
      collector_number: summary.collector_number,
      quantity: summary.copy_count,
      finish: summary.finish,
      condition: summary.condition,
      notes: summary.notes,
      catalog_print_id: summary.catalog_print_id,
      catalog_print: summary.catalog_print
    }
  end

  defp with_requested_summary_id(%CardSummary{} = summary, requested_id) do
    %{summary | id: requested_id}
  end

  defp get_card_copy!(%Scope{} = scope, id) do
    from(card in Card,
      where: card.id == ^id and card.user_id == ^scope.user.id,
      preload: [:catalog_print]
    )
    |> Repo.one!()
  end

  defp card_changeset(%Card{} = card, attrs, %Scope{} = scope) do
    Card.changeset(card, attrs, scope, catalog_print_result: resolve_catalog_print(card, attrs))
  end

  defp apply_card_action(%Ecto.Changeset{} = changeset, action) do
    case Ecto.Changeset.apply_action(changeset, action) do
      {:ok, %Card{} = card} -> {:ok, card}
      {:error, %Ecto.Changeset{} = changeset} -> {:error, changeset}
    end
  end

  defp resolve_catalog_print(%Card{} = card, attrs) do
    case requested_catalog_print_id(card, attrs) do
      nil ->
        :missing

      catalog_print_id ->
        case loaded_catalog_print(card, catalog_print_id) do
          nil -> Catalog.fetch_mtg_print(catalog_print_id)
          catalog_print -> {:ok, catalog_print}
        end
    end
  end

  defp requested_catalog_print_id(%Card{} = card, attrs) when is_map(attrs) do
    attrs
    |> Map.get("catalog_print_id", Map.get(attrs, :catalog_print_id, card.catalog_print_id))
    |> normalize_optional_value()
  end

  defp requested_catalog_print_id(%Card{} = card, attrs) when is_list(attrs) do
    attrs
    |> Enum.into(%{})
    |> requested_catalog_print_id(card)
  end

  defp requested_catalog_print_id(%Card{} = card, _attrs), do: card.catalog_print_id

  defp requested_catalog_print_id(attrs, %Card{} = card),
    do: requested_catalog_print_id(card, attrs)

  defp loaded_catalog_print(
         %Card{catalog_print_id: id, catalog_print: catalog_print},
         requested_id
       )
       when id == requested_id and is_struct(catalog_print) do
    catalog_print
  end

  defp loaded_catalog_print(_card, _requested_id), do: nil

  defp normalize_optional_value(nil), do: nil

  defp normalize_optional_value(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(value), do: value

  defp capture_snapshot_after_write(%Scope{} = scope, source) do
    case Analytics.capture_current_day(scope, source: source) do
      {:ok, _result} -> :ok
      {:error, _reason} -> :ok
    end
  end

  defp value_desc_before?(left, right) do
    case compare_estimated_value_desc(left.estimated_value_usd, right.estimated_value_usd) do
      :lt -> true
      :gt -> false
      :eq -> identity_sort_key(left) <= identity_sort_key(right)
    end
  end

  defp compare_estimated_value_desc(nil, nil), do: :eq
  defp compare_estimated_value_desc(nil, _value), do: :gt
  defp compare_estimated_value_desc(_value, nil), do: :lt

  defp compare_estimated_value_desc(%D{} = left, %D{} = right) do
    case D.compare(left, right) do
      :gt -> :lt
      :lt -> :gt
      :eq -> :eq
    end
  end

  defp identity_sort_key(summary) do
    {
      String.downcase(summary.name || ""),
      summary.set_code || "",
      summary.collector_number || "",
      enum_sort_key(summary.finish),
      enum_sort_key(summary.condition),
      notes_sort_key(summary.notes)
    }
  end

  defp enum_sort_key(nil), do: ""
  defp enum_sort_key(value) when is_atom(value), do: Atom.to_string(value)
  defp enum_sort_key(value) when is_binary(value), do: String.downcase(value)
  defp enum_sort_key(value), do: value

  defp notes_sort_key(nil), do: {1, ""}
  defp notes_sort_key(value), do: {0, String.downcase(value)}

  defp add_decimal(%D{} = current, %D{} = value), do: D.add(current, value)
  defp add_decimal(%D{} = current, _value), do: current

  defp increment_status(count, status, status), do: count + 1
  defp increment_status(count, _status, _target), do: count
end

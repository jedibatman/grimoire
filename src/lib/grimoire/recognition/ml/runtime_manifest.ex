defmodule Grimoire.Recognition.ML.RuntimeManifest do
  @moduledoc """
  Builders and readers for native runtime manifests backed by downloaded Tier A
  reference images.
  """

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.Manifest

  @type card :: map()

  @doc """
  Builds runtime-manifest cards from capture and derived-label rows.
  """
  @spec build([map()], [map()], keyword()) :: %{cards: [card()], skipped: map()}
  def build(captures, labels, opts \\ []) when is_list(captures) and is_list(labels) do
    output_path =
      Keyword.get(opts, :output_path) ||
        ML.workspace_path(["manifests", "reference_runtime_manifest.json"])

    labels_by_capture_id = Map.new(labels, &{Map.get(&1, "capture_id"), &1})

    {cards, skipped} =
      Enum.reduce(captures, {[], skipped_counts()}, fn capture, {cards, skipped} ->
        case build_card(capture, labels_by_capture_id, output_path) do
          {:ok, card} ->
            {[card | cards], skipped}

          {:skip, reason} ->
            {cards, Map.update!(skipped, reason, &(&1 + 1))}
        end
      end)

    cards =
      cards
      |> Enum.reverse()
      |> Enum.sort_by(&sort_key/1)
      |> maybe_one_per_oracle(Keyword.get(opts, :one_per_oracle, false))
      |> maybe_limit(Keyword.get(opts, :limit))

    %{cards: cards, skipped: skipped}
  end

  @doc """
  Builds and writes a runtime manifest file from capture and derived-label
  manifests.
  """
  @spec build_file!(String.t(), String.t(), String.t(), keyword()) :: map()
  def build_file!(captures_path, labels_path, output_path, opts \\ []) do
    captures = Manifest.read_rows!(captures_path)
    labels = Manifest.read_rows!(labels_path)

    %{cards: cards, skipped: skipped} =
      build(captures, labels, Keyword.put(opts, :output_path, output_path))

    if cards == [] do
      raise "runtime manifest contains no cards with downloaded reference images"
    end

    write_cards!(output_path, cards)

    %{
      output_path: output_path,
      card_count: length(cards),
      unique_oracle_count: cards |> Enum.map(& &1["oracle_card_id"]) |> Enum.uniq() |> length(),
      skipped: skipped,
      digest: digest!(output_path)
    }
  end

  @doc """
  Writes runtime-manifest cards as JSON.
  """
  @spec write_cards!(String.t(), [card()]) :: String.t()
  def write_cards!(output_path, cards) when is_list(cards) do
    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    payload = %{"cards" => cards}
    File.write!(output_path, Jason.encode_to_iodata!(payload, pretty: true))
    output_path
  end

  @doc """
  Reads runtime-manifest cards from disk.
  """
  @spec read_cards!(String.t()) :: [card()]
  def read_cards!(path) do
    path
    |> File.read!()
    |> Jason.decode!()
    |> case do
      %{"cards" => cards} when is_list(cards) -> cards
      _other -> raise "runtime manifest is missing a cards array"
    end
  end

  @doc """
  Returns a stable SHA-256 digest for a runtime manifest file.
  """
  @spec digest!(String.t()) :: String.t()
  def digest!(path) do
    path
    |> File.read!()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp build_card(capture, labels_by_capture_id, output_path) do
    capture_id = Map.get(capture, "capture_id")
    label = Map.get(labels_by_capture_id, capture_id)

    with {:ok, capture_id} <- required_value(capture_id, :missing_capture_id),
         {:ok, image_path} <- required_value(Map.get(capture, "image_path"), :missing_image_path),
         {:ok, oracle_card_id} <-
           required_value(
             Map.get(capture, "oracle_card_id") || (label && Map.get(label, "oracle_card_id")),
             :missing_oracle_card_id
           ),
         {:ok, name} <- required_value(label && Map.get(label, "title_text"), :missing_name),
         resolved_image_path <- resolve_image_path(image_path),
         :ok <- ensure_download_exists(resolved_image_path) do
      {:ok,
       runtime_card(capture, capture_id, oracle_card_id, name, resolved_image_path, output_path)}
    else
      {:skip, reason} -> {:skip, reason}
    end
  end

  defp runtime_card(capture, capture_id, oracle_card_id, name, resolved_image_path, output_path) do
    %{
      "capture_id" => capture_id,
      "oracle_card_id" => oracle_card_id,
      "name" => name,
      "image_path" => relative_image_path(resolved_image_path, output_path),
      "print_id" => Map.get(capture, "print_id"),
      "set_code" => Map.get(capture, "set_code"),
      "collector_number" => Map.get(capture, "collector_number")
    }
  end

  defp required_value(value, reason) when is_binary(value) do
    case String.trim(value) do
      "" -> {:skip, reason}
      trimmed -> {:ok, trimmed}
    end
  end

  defp required_value(_value, reason), do: {:skip, reason}

  defp resolve_image_path(path) do
    case Path.type(path) do
      :absolute -> path
      _relative -> ML.workspace_path([path])
    end
  end

  defp ensure_download_exists(path) do
    if File.regular?(path), do: :ok, else: {:skip, :missing_download}
  end

  defp relative_image_path(image_path, output_path) do
    image_path = Path.expand(image_path)
    output_dir = Path.dirname(Path.expand(output_path))
    workspace_root = Path.expand(ML.workspace_root())

    if within_workspace?(image_path, workspace_root) and
         within_workspace?(output_dir, workspace_root) do
      output_depth =
        output_dir
        |> Path.relative_to(workspace_root)
        |> path_segments()
        |> length()

      upward_segments = List.duplicate("..", output_depth)

      image_path
      |> Path.relative_to(workspace_root)
      |> path_segments()
      |> then(&(upward_segments ++ &1))
      |> Path.join()
    else
      image_path
    end
  end

  defp within_workspace?(path, workspace_root) do
    path == workspace_root || String.starts_with?(path, workspace_root <> "/")
  end

  defp path_segments("."), do: []
  defp path_segments(path), do: Path.split(path)

  defp maybe_one_per_oracle(cards, false), do: cards
  defp maybe_one_per_oracle(cards, true), do: Enum.uniq_by(cards, & &1["oracle_card_id"])

  defp maybe_limit(cards, nil), do: cards
  defp maybe_limit(cards, limit) when is_integer(limit) and limit > 0, do: Enum.take(cards, limit)
  defp maybe_limit(cards, _limit), do: cards

  defp skipped_counts do
    %{
      missing_capture_id: 0,
      missing_image_path: 0,
      missing_oracle_card_id: 0,
      missing_name: 0,
      missing_download: 0
    }
  end

  defp sort_key(card) do
    {
      Map.get(card, "oracle_card_id"),
      Map.get(card, "name"),
      to_string(Map.get(card, "print_id") || ""),
      Map.get(card, "image_path")
    }
  end
end

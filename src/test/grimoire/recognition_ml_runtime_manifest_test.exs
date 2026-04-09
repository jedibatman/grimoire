defmodule Grimoire.RecognitionMLRuntimeManifestTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.RuntimeManifest

  test "build/3 keeps multiple references per oracle and rewrites relative image paths" do
    tmp_dir =
      Path.join(System.tmp_dir!(), "runtime-manifest-test-#{System.unique_integer([:positive])}")

    workspace_root = Path.join(tmp_dir, "workspace")
    output_path = Path.join([workspace_root, "manifests", "reference_runtime_manifest.json"])
    image_dir = Path.join([workspace_root, "raw", "reference", "lea"])

    File.mkdir_p!(image_dir)

    first_image_path = Path.join(image_dir, "1.jpg")
    second_image_path = Path.join(image_dir, "2.jpg")

    File.write!(first_image_path, "fake-jpg")
    File.write!(second_image_path, "fake-jpg")

    captures = [
      %{
        "capture_id" => "capture-1",
        "oracle_card_id" => "oracle-1",
        "image_path" => "raw/reference/lea/1.jpg",
        "print_id" => "print-1",
        "set_code" => "lea",
        "collector_number" => "1"
      },
      %{
        "capture_id" => "capture-2",
        "oracle_card_id" => "oracle-1",
        "image_path" => "raw/reference/lea/2.jpg",
        "print_id" => "print-2",
        "set_code" => "lea",
        "collector_number" => "2"
      },
      %{
        "capture_id" => "capture-3",
        "oracle_card_id" => "oracle-2",
        "image_path" => "raw/reference/lea/missing.jpg",
        "print_id" => "print-3",
        "set_code" => "lea",
        "collector_number" => "3"
      }
    ]

    labels = [
      %{"capture_id" => "capture-1", "oracle_card_id" => "oracle-1", "title_text" => "Alpha"},
      %{"capture_id" => "capture-2", "oracle_card_id" => "oracle-1", "title_text" => "Alpha"},
      %{"capture_id" => "capture-3", "oracle_card_id" => "oracle-2", "title_text" => "Beta"}
    ]

    previous = Application.get_env(:grimoire, Grimoire.Recognition.ML, [])

    Application.put_env(
      :grimoire,
      Grimoire.Recognition.ML,
      Keyword.put(previous, :workspace_root, workspace_root)
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Grimoire.Recognition.ML, previous)
      File.rm_rf!(tmp_dir)
    end)

    %{cards: cards, skipped: skipped} =
      RuntimeManifest.build(captures, labels, output_path: output_path)

    assert skipped.missing_download == 1
    assert length(cards) == 2

    assert Enum.map(cards, & &1["oracle_card_id"]) == ["oracle-1", "oracle-1"]
    assert Enum.all?(cards, &(&1["image_path"] =~ "../raw/reference/lea/"))
  end

  test "build/3 can collapse to one card per oracle for a smaller bootstrap manifest" do
    tmp_dir =
      Path.join(System.tmp_dir!(), "runtime-manifest-test-#{System.unique_integer([:positive])}")

    workspace_root = Path.join(tmp_dir, "workspace")
    output_path = Path.join([workspace_root, "manifests", "reference_runtime_manifest.json"])
    image_dir = Path.join([workspace_root, "raw", "reference", "lea"])

    File.mkdir_p!(image_dir)
    File.write!(Path.join(image_dir, "1.jpg"), "fake-jpg")
    File.write!(Path.join(image_dir, "2.jpg"), "fake-jpg")

    captures = [
      %{
        "capture_id" => "capture-1",
        "oracle_card_id" => "oracle-1",
        "image_path" => "raw/reference/lea/1.jpg"
      },
      %{
        "capture_id" => "capture-2",
        "oracle_card_id" => "oracle-1",
        "image_path" => "raw/reference/lea/2.jpg"
      }
    ]

    labels = [
      %{"capture_id" => "capture-1", "oracle_card_id" => "oracle-1", "title_text" => "Alpha"},
      %{"capture_id" => "capture-2", "oracle_card_id" => "oracle-1", "title_text" => "Alpha"}
    ]

    previous = Application.get_env(:grimoire, Grimoire.Recognition.ML, [])

    Application.put_env(
      :grimoire,
      Grimoire.Recognition.ML,
      Keyword.put(previous, :workspace_root, workspace_root)
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Grimoire.Recognition.ML, previous)
      File.rm_rf!(tmp_dir)
    end)

    %{cards: cards} =
      RuntimeManifest.build(captures, labels,
        output_path: output_path,
        one_per_oracle: true
      )

    assert length(cards) == 1
    assert hd(cards)["oracle_card_id"] == "oracle-1"
  end
end

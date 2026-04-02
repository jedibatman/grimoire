defmodule Grimoire.RecognitionFixtureTest do
  use ExUnit.Case, async: true

  @bolt_oracle_id "10000000-0000-0000-0000-000000000001"
  @strike_oracle_id "10000000-0000-0000-0000-000000000002"
  @delver_oracle_id "10000000-0000-0000-0000-000000000003"

  @recognition_root Path.expand("../support/fixtures/recognition", __DIR__)
  @smoke_manifest_path Path.join(@recognition_root, "manifest.json")
  @reference_root Path.expand("../../../native/recognizer/assets/reference", __DIR__)
  @reference_manifest_path Path.join(@reference_root, "manifest.json")
  @default_cards_fixture_path Path.expand(
                                "../support/fixtures/files/default_cards_fixture.json",
                                __DIR__
                              )

  @required_reference_entries %{
    @bolt_oracle_id => %{
      "name" => "Lightning Bolt",
      "image_path" => "lightning-bolt.png"
    },
    @strike_oracle_id => %{
      "name" => "Lightning Strike",
      "image_path" => "lightning-strike.png"
    },
    @delver_oracle_id => %{
      "name" => "Delver of Secrets",
      "image_path" => "delver-of-secrets-front.png"
    }
  }

  test "reference manifest stays local and keyed to seeded oracle ids" do
    seeded_oracle_ids = seeded_oracle_ids()

    assert %{"cards" => cards} = read_json!(@reference_manifest_path)
    assert duplicates(Enum.map(cards, & &1["oracle_card_id"])) == []

    cards_by_oracle_id = Map.new(cards, &{&1["oracle_card_id"], &1})

    Enum.each(@required_reference_entries, fn {oracle_card_id, expected} ->
      expected_name = expected["name"]
      expected_image_path = expected["image_path"]

      assert %{
               "oracle_card_id" => ^oracle_card_id,
               "name" => ^expected_name,
               "image_path" => ^expected_image_path
             } = Map.fetch!(cards_by_oracle_id, oracle_card_id)

      assert MapSet.member?(seeded_oracle_ids, oracle_card_id)
      assert_real_png!(@reference_root, expected_image_path)
    end)
  end

  test "smoke manifest encodes clear matches and a degraded low-confidence case with real assets" do
    reference_cards =
      read_json!(@reference_manifest_path)
      |> Map.fetch!("cards")
      |> Map.new(&{&1["oracle_card_id"], &1})

    fixtures =
      read_json!(@smoke_manifest_path)
      |> get_in(["datasets", "smoke"])

    assert is_list(fixtures)
    assert duplicates(Enum.map(fixtures, & &1["id"])) == []

    fixture_by_id = Map.new(fixtures, &{&1["id"], &1})

    assert_fixture!(fixture_by_id["clear-lightning-bolt"], reference_cards,
      type: "match",
      oracle_card_id: @bolt_oracle_id,
      name: "Lightning Bolt"
    )

    assert_fixture!(fixture_by_id["clear-lightning-strike"], reference_cards,
      type: "match",
      oracle_card_id: @strike_oracle_id,
      name: "Lightning Strike"
    )

    assert_fixture!(fixture_by_id["glare-lightning-bolt"], reference_cards,
      type: "no_match",
      oracle_card_id: @bolt_oracle_id,
      name: "Lightning Bolt",
      failure_reason: "low_confidence"
    )

    assert Enum.any?(fixtures, &(get_in(&1, ["expected", "type"]) == "match"))
    assert Enum.any?(fixtures, &(get_in(&1, ["expected", "type"]) == "no_match"))

    refute same_file_contents?(
             @recognition_root,
             "smoke/clear-lightning-bolt.png",
             "smoke/clear-lightning-strike.png"
           )

    refute same_file_contents?(
             @recognition_root,
             "smoke/clear-lightning-bolt.png",
             "smoke/glare-lightning-bolt.png"
           )
  end

  defp assert_fixture!(fixture, reference_cards, expected) do
    assert %{
             "id" => id,
             "path" => relative_path,
             "mime_type" => "image/png",
             "expected" => fixture_expectation
           } = fixture

    assert is_binary(id) and id != ""
    assert_local_relative_path!(relative_path)
    assert_real_png!(@recognition_root, relative_path)

    assert %{
             "type" => expected_type,
             "oracle_card_id" => oracle_card_id,
             "name" => expected_name
           } = fixture_expectation

    assert expected_type == Keyword.fetch!(expected, :type)
    assert oracle_card_id == Keyword.fetch!(expected, :oracle_card_id)
    assert expected_name == Keyword.fetch!(expected, :name)
    assert Map.has_key?(reference_cards, oracle_card_id)
    assert get_in(reference_cards, [oracle_card_id, "name"]) == expected_name

    case expected_type do
      "match" ->
        refute Map.has_key?(fixture_expectation, "failure_reason")

      "no_match" ->
        assert fixture_expectation["failure_reason"] == Keyword.fetch!(expected, :failure_reason)
    end
  end

  defp assert_real_png!(root, relative_path) do
    assert_local_relative_path!(relative_path)

    path = Path.join(root, relative_path)

    assert File.exists?(path)
    assert File.stat!(path).size > 1_024

    {width, height} = png_dimensions!(path)
    assert width > 1
    assert height > 1
  end

  defp assert_local_relative_path!(relative_path) do
    assert is_binary(relative_path) and relative_path != ""
    assert Path.type(relative_path) == :relative
    refute String.contains?(relative_path, "://")
    refute String.starts_with?(relative_path, "../")
  end

  defp seeded_oracle_ids do
    @default_cards_fixture_path
    |> read_json!()
    |> Enum.map(&Map.fetch!(&1, "oracle_id"))
    |> MapSet.new()
  end

  defp same_file_contents?(root, left, right) do
    File.read!(Path.join(root, left)) == File.read!(Path.join(root, right))
  end

  defp read_json!(path) do
    path
    |> File.read!()
    |> Jason.decode!()
  end

  defp duplicates(values) do
    values
    |> Enum.frequencies()
    |> Enum.filter(fn {_value, count} -> count > 1 end)
    |> Enum.map(&elem(&1, 0))
  end

  defp png_dimensions!(path) do
    <<137, 80, 78, 71, 13, 10, 26, 10, _length::32, 73, 72, 68, 82, width::32, height::32,
      _rest::binary>> = File.read!(path)

    {width, height}
  end
end

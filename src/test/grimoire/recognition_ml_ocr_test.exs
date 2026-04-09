defmodule Grimoire.RecognitionMLOcrTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.OCR

  @lightning_bolt_path Path.expand(
                         "../../../native/recognizer/assets/reference/lightning-bolt.png",
                         __DIR__
                       )

  test "extract_regions reads title, type line, and collector strip from a reference image" do
    if OCR.available?() do
      regions = OCR.extract_regions(@lightning_bolt_path, "single_face_physical", "normal")

      assert regions.title.normalized_text =~ "Lightning Bolt"
      assert regions.type_line.normalized_text =~ "Nnstant"
      assert regions.collector_strip.normalized_text =~ "#146"
    else
      :ok
    end
  end
end

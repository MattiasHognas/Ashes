// expect: 6 2 4.5 value7 1000
// A constrained merge passed as a fold's folder runs as a copy at each value type; a merged value from released maps stays readable
let mergeOne acc key value =
    match Ashes.Collection.Map.getWith(Ashes.Text.compare)(key)(acc) with
        | None -> Ashes.Collection.Map.setWith(Ashes.Text.compare)(key)(value)(acc)
        | Some(e) -> Ashes.Collection.Map.setWith(Ashes.Text.compare)(key)(e + value)(acc)

let merge a b = Ashes.Collection.Map.foldLeft(mergeOne)(a)(b)

let of2 k1 v1 k2 v2 =
    Ashes.Collection.Map.empty
    |> Ashes.Collection.Map.setWith(Ashes.Text.compare)(k1)(v1)
    |> Ashes.Collection.Map.setWith(Ashes.Text.compare)(k2)(v2)

let valueOr d k m =
    match Ashes.Collection.Map.getWith(Ashes.Text.compare)(k)(m) with
        | Some(v) -> v
        | None -> d

let ints =
    9
    |> of2("x")(5)("z")
    |> merge(of2("x")(1)("y")(2))

let floats =
    9.0
    |> of2("x")(3.0)("z")
    |> merge(of2("x")(1.5)("y")(2.0))

let keptText (n: Int) =
    (let m =
        "c"
        |> of2("a")(Ashes.Text.fromInt(n))("c")
        |> merge(of2("a")("value")("b")("b"))
    in valueOr("none")("a")(m))

let kept = keptText(7)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(valueOr(0)("x")(ints)) + " " + Ashes.Text.fromInt(valueOr(0)("y")(ints)) + " " + Ashes.Text.fromFloat(valueOr(0.0)("x")(floats)) + " " + kept + " " + Ashes.Text.fromInt(spent))

// expect: 6 2 9 4.5 7ab;1 3;125250;6 9;1000
// A program declaring a non-regular type asks every function value it applies for the owners behind
// the closure returned. The library's fold over a map still takes the map it is given over, so a merge
// built with it returns one it owns. Merges at three value types, 0, 1 and 2 entries, 500 merges, and
// merged maps read again after 1,000 further allocations.
type Tree(a) =
    | Leaf
    | Branch(a, Tree((a, a)))

let num (n: Int) = Ashes.Text.fromInt(n)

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

let empty = Ashes.Collection.Map.empty

let one k v = Ashes.Collection.Map.setWith(Ashes.Text.compare)(k)(v)(empty)

let ints =
    9
    |> of2("x")(5)("z")
    |> merge(of2("x")(1)("y")(2))

let floats =
    9.0
    |> of2("x")(3.0)("z")
    |> merge(of2("x")(1.5)("y")(2.0))

let texts =
    "c"
    |> of2("x")("ab")("z")
    |> merge(of2("x")(num(7))("y")("b"))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + valueOr(0)("k")(n
        |> of2("k")(1)("j")
        |> merge(one("k")(n))) - valueOr(0)("k")(1
        |> one("j")
        |> merge(one("k")(1))) + 0 * valueOr(0)("k")(merge(one("k")(1))(empty)))

let small =
    num(1
    |> one("k")
    |> merge(empty)
    |> valueOr(0)("k")) + " " + num(empty
    |> merge(one("k")(3))
    |> valueOr(0)("k"))

let first =
    num(valueOr(0)("x")(ints)) + " " + num(valueOr(0)("y")(ints)) + " " + num(valueOr(0)("z")(ints)) + " " + Ashes.Text.fromFloat(valueOr(0.0)("x")(floats)) + " " + valueOr("none")("x")(texts)

let total = repeat(500)(0)

let noise = churn(1000)([])

Ashes.IO.print(first + ";" + small + ";" + num(total) + ";" + num(valueOr(0)("x")(ints)) + " " + num(valueOr(0)("z")(ints)) + ";" + num(noise))

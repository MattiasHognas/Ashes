// expect: 100 x -1 none label42 1000
// A comparator-constrained lookup used at Int and Str keys gets one copy per key type; a value read out of a released map is kept
let cmp a b =
    if a == b
    then 0
    else
        if a <= b
        then -1
        else 1

let valOf d k m =
    match Ashes.Collection.Map.getWith(cmp)(k)(m) with
        | None -> d
        | Some(v) -> v

let ints = Ashes.Collection.Map.setInt(0)(100)(Ashes.Collection.Map.empty)

let strs = Ashes.Collection.Map.setStr("a")("x")(Ashes.Collection.Map.empty)

let keep (n: Int) =
    (let m = Ashes.Collection.Map.setStr("k")("label" + Ashes.Text.fromInt(n))(Ashes.Collection.Map.empty)
    in valOf("none")("k")(m))

let kept = keep(42)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(valOf(-1)(0)(ints)) + " " + valOf("none")("a")(strs) + " " + Ashes.Text.fromInt(valOf(-1)(5)(ints)) + " " + valOf("none")("b")(strs) + " " + kept + " " + Ashes.Text.fromInt(spent))

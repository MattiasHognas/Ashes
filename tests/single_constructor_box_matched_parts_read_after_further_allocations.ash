// The parts of a single-constructor value destructured once are returned from the function; the
// list part is taken from a fresh tuple released right after the call. Both parts are read after
// 1,000 further allocations.
// expect: b3:x1x2x3|0
type Box =
    | Box(Str, List(Str))

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let firstOf (pair: (List(Str), Str)) =
    match pair with
        | (items, _) -> items

let work (n: Int) =
    (let box =
        (build(n)([]), "tag" + Ashes.Text.fromInt(n))
        |> firstOf
        |> Box("b" + Ashes.Text.fromInt(n))
    in
        match box with
            | Box(name, more) -> (name, more))

let kept = work(3)

let spent = noise(1000)(0)

match kept with
    | (name, more) -> Ashes.IO.print(name + ":" + join(more)("") + "|" + Ashes.Text.fromInt(spent - spent))

// A single-constructor value destructured once returns one of its fresh lists and drops the other;
// the returned list is read after 1,000 further allocations.
// expect: x1x2x3x4|0
type Pair =
    | Pair(List(Str), List(Str))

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

let work (n: Int) =
    match []
    |> build(n + 100)
    |> Pair(build(n)([])) with
        | Pair(kept, _) -> kept

let kept = work(4)

let spent = noise(1000)(0)

Ashes.IO.print(join(kept)("") + "|" + Ashes.Text.fromInt(spent - spent))

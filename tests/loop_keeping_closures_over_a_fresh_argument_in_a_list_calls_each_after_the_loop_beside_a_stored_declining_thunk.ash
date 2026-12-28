// expect: ;;;;|c1!;c1z!;c1!;c1!;11 11|c12!c1!;c12z!c1z!;c12!c1!;c12!c1!;122 12211 11|3500/4500/3500/3500 1000 used!
// A loop builds a string or a list each iteration, hands it to a function returning a closure over
// it, and keeps the closure in the list it accumulates: named by a let and consed as it is, inside
// a pair, applied to a second argument first, matched out of a pair, or through a function taking
// the list. The string of the iteration before was freed at the back edge while the kept closure
// still read it. Zero, one, two and a thousand iterations, every closure called after the loop and
// after a thousand further allocations. Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let shout (s: Str) =
    given (u: Unit) -> s + "!"

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let three (s: Str) (t: Str) =
    given (u: Unit) -> s + t + "!"

let pairOf (s: Str) =
    given (n: Int) ->
        (given (u: Unit) -> s + "!", n)

let text (i: Int) =
    []
    |> build(i % 4)
    |> joinAll("c")

let recursive callAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(f(Unit) + acc)

let recursive callPairs fs (acc: Str) =
    match fs with
        | [] -> acc
        | (f, _) :: rest -> callPairs(rest)(f(Unit) + acc)

let recursive named (i: Int) acc =
    if i <= 0
    then acc
    else
        let r =
            i
            |> text
            |> shout
        in named(i - 1)(r :: acc)

let recursive applied (i: Int) acc =
    if i <= 0
    then acc
    else
        let stage =
            i
            |> text
            |> three
        in applied(i - 1)(stage("z") :: acc)

let recursive paired (i: Int) acc =
    if i <= 0
    then acc
    else
        let r =
            i
            |> text
            |> shout
        in paired(i - 1)((r, i) :: acc)

let recursive matched (i: Int) acc =
    if i <= 0
    then acc
    else
        let stage =
            i
            |> text
            |> pairOf
        in
            match stage(i) with
                | (f, _) -> matched(i - 1)(f :: acc)

let joinTwo acc fs =
    match fs with
        | f :: g :: _ -> f :: g :: acc
        | _ -> acc

let recursive handed (i: Int) acc =
    if i <= 0
    then acc
    else
        let r =
            []
            |> build(i % 4)
            |> countOf
        in
            [r, given (u: Unit) -> r(u) + " "]
            |> joinTwo(acc)
            |> handed(i - 1)

let all (n: Int) =
    callAll(named(n)([]))("") + ";" + callAll(applied(n)([]))("") + ";" + callPairs(paired(n)([]))("") + ";" + callAll(matched(n)([]))("") + ";" + callAll(handed(n)([]))("")

let size (s: Str) =
    s
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

let many = named(1000)([])

let manyApplied = applied(1000)([])

let manyPaired = paired(1000)([])

let manyMatched = matched(1000)([])

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(all(0) + "|" + all(1) + "|" + all(2) + "|" + size(callAll(many)("")) + "/" + size(callAll(manyApplied)("")) + "/" + size(callPairs(manyPaired)("")) + "/" + size(callAll(manyMatched)("")) + " " + Ashes.Text.fromInt(count) + " " + usedThunk(0))

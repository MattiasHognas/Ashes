// expect: used! 100c0 101c1% 102c2% 300c200% c10%c11%c12%c13%c14%c15% 13,14c12% 5f1%5f3%5f1%5 0 6 12 600000 2000
// The thunk's closures are kept in a list that is read later, so their type stays out of counted data.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "%"
        | [] -> "none"

let recursive deep (n: Int) =
    if n == 0
    then
        given (x: Int) -> (x, "c0")
    else
        let tag = tagOf(["c" + num(n)])
        in
            let prev = deep(n - 1)
            in
                let pairUp x = (x + 1, tag)
                in
                    let hold =
                        given (u: Int) ->
                            match prev(u) with
                                | (a, _t) -> pairUp(a)
                    in hold

let recursive forked (n: Int) =
    if n == 0
    then
        given (x: Int) -> num(x)
    else
        let tag = tagOf(["f" + num(n)])
        in
            let left = forked(n - 1)
            in
                let right = forked(n - 1)
                in
                    if n == 2
                    then left
                    else
                        given (x: Int) -> left(x) + tag + right(x)

let recursive build (i: Int) (acc: List(Int -> (Int, Str))) =
    if i == 0
    then acc
    else build(i - 1)(deep(9 + i) :: acc)

let recursive applied (fs: List(Int -> (Int, Str))) (last: Str) =
    match fs with
        | [] -> last
        | f :: rest ->
            match f(0) with
                | (_a, t) -> applied(rest)(last + t)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        match deep(3)(i) with
            | (a, t) -> loop(i - 1)(acc + a - i + Ashes.Text.byteLength(t))

let shown n =
    match deep(n)(100) with
        | (a, t) -> num(a) + t

let kept = build(6)([])

let twice = deep(12)

let fork = forked(3)

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let again =
    match (twice(1), twice(2)) with
        | ((a, _), (b, t)) -> num(a) + "," + num(b) + t

let line =
    shown(0) + " " + shown(1) + " " + shown(2) + " " + shown(200) + " " + applied(kept)("") + " " + again + " " + fork(5) + " " + num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(2)(0)) + " " + num(loop(100000)(0)) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | first :: _ -> first
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

Ashes.IO.print(usedThunk(0) + " " + line)

// expect: used! 0 0 0 1000 | 164 76 176 1314 | 627 176 316 1498 | 20496 6720 8850 20620 | 35038 36499 10890 36480
// A loop hands a closure its function captured to a call in every round and keeps the calls' answers,
// pairs and lists holding that closure. The captured closure is a top-level one, or one a let of the
// function around the loop bound, which returns before the answers are read, or one a helper the loop
// calls captured. The answers are kept, dropped, or read for a number only. 0, 1, 2 and 60 rounds,
// read twice after 1,000 allocations.
// Beside a declining thunk that data keeps.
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
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) ->
            x + Ashes.Collection.List.length(xs) + Ashes.Text.byteLength(Ashes.Text.join("")(xs)))

let recursive pick (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n == 0
    then (a, b)
    else pick(n - 1)(b)(a)

let both (n: Int) (a: Int -> Int) (b: Int -> Int) =
    if n % 2 == 0
    then [a, b]
    else [b, a, b]

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | (f, g) :: rest -> total(rest)(acc + f(1) * 3 + g(1))

let recursive totalOf fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> totalOf(rest)(acc * 3 % 100003 + f(2))

let recursive totals ls (acc: Int) =
    match ls with
        | [] -> acc
        | l :: rest -> totals(rest)(acc + totalOf(l)(1))

let shared = mk(40)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(pick(i % 5)(shared)(mk(i % 3)) :: acc)

let around (n: Int) =
    (let own = mk(n % 7 + 5)
    in
        let recursive go (i: Int) acc =
            if i <= 0
            then acc
            else go(i - 1)(pick(i % 3)(own)(own) :: acc)
        in go(n)([]))

let lists (n: Int) =
    (let own = mk(n % 5 + 9)
    in
        let recursive go (i: Int) acc =
            if i <= 0
            then acc
            else
                go(i - 1)(both(i)(own)(mk(i % 4)) :: acc)
        in go(n)([]))

let numbers (n: Int) =
    (let own = mk(n % 3 + 2)
    in
        let recursive go (i: Int) (sum: Int) =
            if i <= 0
            then sum
            else
                match pick(i % 4)(own)(shared) with
                    | (f, g) -> go(i - 1)(sum + f(i) * 2 + g(i))
        in go(n)(0))

let recursive again (i: Int) (sum: Int) =
    if i <= 0
    then sum
    else
        again(i - 1)(sum + total(around(i % 6))(0) + totals(lists(i % 6))(0) + Ashes.Collection.List.length(keep(3)([])))

let over i = pick(i % 5)(shared)(shared)

let one i =
    match over(i) with
        | (f, _) -> f

let recursive last (i: Int) (acc: Int) p =
    if i <= 0
    then acc + total([p])(0)
    else
        i
        |> over
        |> last(i - 1)(acc + total([p])(0))

let recursive single (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else single(i - 1)(acc + one(i)(i))

let recursive overs (i: Int) acc =
    if i <= 0
    then acc
    else overs(i - 1)(over(i) :: acc)

let show ps qs ls =
    Ashes.Text.fromInt(total(ps)(0)) + " " + Ashes.Text.fromInt(total(qs)(0)) + " " + Ashes.Text.fromInt(totals(ls)(0))

let line n =
    (let ps = keep(n)([])
    in
        let qs = around(n)
        in
            let ls = lists(n)
            in
                let first = show(ps)(qs)(ls)
                in
                    let noise =
                        []
                        |> build(1000)
                        |> Ashes.Collection.List.length
                    in
                        if first == show(ps)(qs)(ls)
                        then first + " " + Ashes.Text.fromInt(numbers(n) + noise)
                        else "changed")

Ashes.IO.print(usedThunk(0) + " " + line(0) + " | " + line(1) + " | " + line(2) + " | " + line(60) + " | " + Ashes.Text.fromInt(again(50)(0)) + " " + Ashes.Text.fromInt(last(60)(0)((mk(1), mk(2)))) + " " + Ashes.Text.fromInt(single(60)(0)) + " " + Ashes.Text.fromInt(total(overs(60)([]))(0)))

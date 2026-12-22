// expect: used! 9;12;12;1000
// A recursive function conses a closure onto its own call's result; each call takes the copy over, and
// the lists are read after 1,000 further allocations. Beside a used generic thunk.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive mk (n: Int) =
    if n == 0
    then []
    else
        let s = "m" + Ashes.Text.fromInt(n)
        in
            (given (x: Int) -> s + Ashes.Text.fromInt(x)) :: mk(n - 1)

let recursive mk2 (tag: Str) (n: Int) =
    if n == 0
    then []
    else
        (given (x: Int) -> tag + Ashes.Text.fromInt(x + n)) :: mk2(tag)(n - 1)

let recursive count (fs: List(Int -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            count(rest)(acc + Ashes.Text.byteLength(f(1)))

let keepTwo (n: Int) =
    (let xs = mk(n)
    in (xs, xs))

let a = mk(3)

let b = mk2("t" + Ashes.Text.fromInt(3))(4)

let e = keepTwo(2)

let noise = churn(1000)([])

let ne =
    match e with
        | (p, q) -> count(p)(0) + count(q)(0)

Ashes.IO.print(Ashes.Text.fromInt(count(a)(0)) + ";" + Ashes.Text.fromInt(count(b)(0)) + ";" + Ashes.Text.fromInt(ne) + ";" + Ashes.Text.fromInt(noise))

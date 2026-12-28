// expect: 1q1004 1q1q1q1q1010 | 2168 2168
// `levels` adds values of an open type, so the closure it returns is made from a dictionary, and
// `f`, bound to one of its results, still takes that dictionary: the closure in `f` is of another
// type than the one `f` shows. The closure `build` returns captures `f` and leaves the scope the
// environment of `f` was built in. Its counted copy took `f` along without what `f` captures, and
// the next allocations overwrote it. The returned closures are called after further allocations,
// alone, and kept in a list and called twice.
let make (n: Int) = Ashes.Text.fromInt(n) + "q"

let recursive churn (i: Int) acc =
    if i <= 0
    then acc
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let build (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let recursive levels (n: Int) =
            if n == 0
            then
                given (x) -> (x + x, base)
            else
                let below = levels(n - 1)
                in
                    given (x) ->
                        match below(x) with
                            | (a, s) -> (a + x, s + base)
        in
            let f = levels(depth)
            in
                given (x: Int) -> f(x))

let recursive collect (i: Int) acc =
    if i <= 0
    then acc
    else collect(i - 1)(build(i)(3) :: acc)

let recursive total fs acc =
    match fs with
        | [] -> acc
        | f :: rest ->
            match f(2) with
                | (a, s) -> total(rest)(acc + a + Ashes.Text.byteLength(s))

let shallow = build(1)(0)

let deep = build(1)(3)

let kept = collect(100)([])

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show p more =
    match p with
        | (a, s) -> s + Ashes.Text.fromInt(a + more)

Ashes.IO.print(show(shallow(2))(spare) + " " + show(deep(2))(spare) + " | " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(kept)(0)))

// expect: 10 10 10
// A loop whose next state is the closure answered by a closure the round built into a tuple and matched out of it: the tuple and the closure in it are released at the back edge once the answer is the loop's own, over 1,000 rounds; a function returning such an answer returns a closure of its own, read after 1,000 further allocations
let num (n: Int) = Ashes.Text.fromInt(n)

let base = "x"

let recursive deep (n: Int) =
    if n == 0
    then
        let cap =
            given (u: Int) -> u
        in
            given (x: Int) -> cap
    else
        let prev = deep(n - 1)
        in
            let cap =
                let s = base + num(n) + num(n * 1000003)
                in
                    given (u: Int) -> Ashes.Text.byteLength(s) + u
            in
                given (x: Int) ->
                    match prev(x) with
                        | _ -> cap

let recursive viaTuple (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        match (deep(2), i) with
            | (f, _) ->
                1
                |> f
                |> viaTuple(i + 1)(n)

let recursive viaNested (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        match (num(i), deep(2)) with
            | (_, f) ->
                1
                |> f
                |> viaNested(i + 1)(n)

let answer (n: Int) =
    match (deep(n), n) with
        | (f, _) -> f(1)

let recursive churn (n: Int) (acc: List(Str)) =
    match n with
        | 0 -> Ashes.Collection.List.length(acc)
        | _ -> churn(n - 1)(num(n) :: acc)

let a =
    viaTuple(0)(1000)(given (u: Int) -> u)

let b =
    viaNested(0)(1000)(given (u: Int) -> u)

let g = answer(2)

Ashes.IO.print(num(a) + " " + num(b) + " " + num(g(churn(1000)([]) - 999)))

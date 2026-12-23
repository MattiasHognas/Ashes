// expect: 10 10 10
// A loop whose next state is the closure answered by a closure the round built and matched out of a list or an Option: the matched closure and all it reached are released at the back edge once its answer is the loop's own, over 1,000 rounds, and the state is read after 1,000 further allocations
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

let recursive viaList (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        match [deep(2)] with
            | f :: _ ->
                1
                |> f
                |> viaList(i + 1)(n)
            | [] -> 0

let recursive viaOption (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        match 2
        |> deep
        |> Some with
            | Some(f) ->
                1
                |> f
                |> viaOption(i + 1)(n)
            | None -> 0

let recursive viaLet (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        let f = deep(2)
        in
            1
            |> f
            |> viaLet(i + 1)(n)

let recursive churn (n: Int) (acc: List(Str)) =
    match n with
        | 0 -> Ashes.Collection.List.length(acc)
        | _ -> churn(n - 1)(num(n) :: acc)

let a =
    viaList(0)(1000)(given (u: Int) -> u)

let b =
    viaOption(0)(1000)(given (u: Int) -> u)

let c =
    viaLet(0)(1000)(given (u: Int) -> u)

Ashes.IO.print(num(a + churn(1000)([]) - 1000) + " " + num(b) + " " + num(c))

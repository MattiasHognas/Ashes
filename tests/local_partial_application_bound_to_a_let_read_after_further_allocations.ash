// expect: 1021ab7#|1021x1#|1000
// A local two-parameter function over a let owner, partially applied and bound to a let: the
// closure the call returns is the caller's own, released at the scope's end; it is applied after
// 1,000 further allocations, the source list released right after the call.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (a: Int) (x: Int) = (x + a, tag)
        in
            let f = pairUp(1)
            in
                let spent = churn(1000)([])
                in
                    match f(20 + spent) with
                        | (v, t) -> Ashes.Text.fromInt(v) + t)

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let count = churn(1000)([])

Ashes.IO.print(first + "|" + run(["x" + Ashes.Text.fromInt(1)]) + "|" + Ashes.Text.fromInt(count))

// expect: 23ab7#ab7#/1003ab7#|23x1#x1#/1003x1#|1000
// A local partial application bound to a let is handed to a top-level function that applies it
// twice, then applied again by the caller: the callee only borrows it, and the closure is
// released once, at the scope's end; read after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let applyTwice (g: Int -> (Int, Str)) (n: Int) =
    match g(n) with
        | (v, t) ->
            match g(v) with
                | (w, u) -> Ashes.Text.fromInt(w) + t + u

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
                let viaCallee = applyTwice(f)(21)
                in
                    let spent = churn(1000)([])
                    in
                        match f(2 + spent) with
                            | (v, t) -> viaCallee + "/" + Ashes.Text.fromInt(v) + t)

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let count = churn(1000)([])

Ashes.IO.print(first + "|" + run(["x" + Ashes.Text.fromInt(1)]) + "|" + Ashes.Text.fromInt(count))

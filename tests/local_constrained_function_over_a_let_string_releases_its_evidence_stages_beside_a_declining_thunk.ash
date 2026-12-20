// expect: 40ab7 3.0ab7 1000
// A local constrained function capturing a string bound from a released list is applied at two types: each evidence stage retains the string and is released after its call, the enclosing function releases its own reference, and the result is read after 1,000 further allocations, beside an unused declining generic thunk
let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            match pairUp(20) with
                | (v, t) ->
                    Ashes.Text.fromInt(v) + t + " " + (match pairUp(1.5) with
                        | (w, u) -> Ashes.Text.fromFloat(w) + u))

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let thunk f x =
    given (_u) -> f(x)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

Ashes.IO.print(first + " " + Ashes.Text.fromInt(spent))

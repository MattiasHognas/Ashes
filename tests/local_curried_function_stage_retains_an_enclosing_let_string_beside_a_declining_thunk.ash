// expect: 21ab7 5ab7 1000
// A curried local function's stage reads a string bound from a released list in the enclosing function: each stage retains the string and is released after its call, the enclosing function releases its own reference, and the result is read after 1,000 further allocations, beside an unused declining generic thunk
let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let mk (k: Int) =
            given (x) -> Ashes.Text.fromInt(x + k) + tag
        in mk(1)(20) + " " + mk(2)(3))

let first = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let thunk f x =
    given (_u) -> f(x)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

Ashes.IO.print(first + " " + Ashes.Text.fromInt(spent))

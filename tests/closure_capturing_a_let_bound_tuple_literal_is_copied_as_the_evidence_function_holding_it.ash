// A factory returns a closure capturing a let-bound pair of a function and a scalar. The pair is a
// constrained value whose definition is a tuple literal, lowered as a function of its evidence
// building the pair at every read: the environment copy must judge the capture by the closure the
// slot holds, not by the source's aggregate type — a tuple-shaped copy reads the closure cell's
// fields as elements and copies the code pointer as a closure. Both match arms of the tag feed it.
// expect: 14 b! 14 none
let through (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                given (y) ->
                    match p with
                        | (f, n) -> f(y + n))

let first =
    match through(["b"])(6) with
        | (v, t) -> Ashes.Text.fromInt(v) + " " + t

let second =
    match through([])(6) with
        | (v, t) -> Ashes.Text.fromInt(v) + " " + t

Ashes.IO.print(first + " " + second)

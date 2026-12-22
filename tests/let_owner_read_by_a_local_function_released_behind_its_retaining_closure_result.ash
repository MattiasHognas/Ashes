// expect: 2a1!|b2?4|6c3|11d4!e5?2233f6|2000
// A let owner read by a local function stays readable through the closure a call of that function
// returns: released at the let's end when the closure retained it or, reading it through another local
// closure, was copied with that closure onto the counted heap; kept when the closure reads a part of a
// list; bound and applied, and applied in the same curried call, read after 1,000 further allocations.
let keepA (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let mk (k: Int) =
            given (x) -> Ashes.Text.fromInt(x + k) + tag
        in mk(1))

let keepB (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "?"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) =
                given (x) ->
                    x + k
                    |> Ashes.Text.fromInt
                    |> h
            in mk(2))

let keepC (xs: List(Str)) =
    (let ys = Ashes.Collection.List.append(xs)(["z"])
    in
        match ys with
            | h :: _ ->
                let mk (k: Int) =
                    given (x) -> Ashes.Text.fromInt(x + k) + h
                in mk(3)
            | [] ->
                given (x) -> Ashes.Text.fromInt(x))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let fa = keepA(["a" + Ashes.Text.fromInt(1)])

let fb = keepB(["b" + Ashes.Text.fromInt(2)])

let fc = keepC(["c" + Ashes.Text.fromInt(3)])

let count = churn(1000)([])

let direct = keepA(["d" + Ashes.Text.fromInt(4)])(10) + keepB(["e" + Ashes.Text.fromInt(5)])(20) + keepC(["f" + Ashes.Text.fromInt(6)])(30)

let more = churn(1000)([])

Ashes.IO.print(fa(1) + "|" + fb(2) + "|" + fc(3) + "|" + direct + "|" + Ashes.Text.fromInt(count + more))

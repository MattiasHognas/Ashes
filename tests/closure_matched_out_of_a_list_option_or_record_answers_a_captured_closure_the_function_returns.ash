// expect: 102401 102401 102401 102403 102401
// A recursive function returns a closure over the closure its own call returned, so the closure is
// reference counted. Its application answers a closure it captured, without a reference. A
// function that builds a list, an Option or a record around such a closure, matches the closure
// out and returns what it answers released the closure at its return, and with it the environment
// holding the answer. The captured closure owns a 100 KB text so that the freed text is unmapped
// and a plain run fails. Covered: the list, the Option, the record, an answer applied inside the
// function beside a second application, and an answer read after a thousand further allocations.
type Holder =
    | fn: Int -> Int -> Int

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive grow (n: Int) (s: Str) =
    if n == 0
    then s
    else grow(n - 1)(s + s)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let base = grow(10)("0123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789")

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
                let s = base + num(n)
                in
                    given (u: Int) -> Ashes.Text.byteLength(s) + u
            in
                given (x: Int) ->
                    match prev(x) with
                        | _ -> cap

let read (r: Int -> Int) =
    (let noise =
        []
        |> churn(1000)
        |> Ashes.Collection.List.length
    in r(0) + noise - 1000)

let fromList (n: Int) =
    match [deep(n)] with
        | f :: _ -> f(1)
        | [] -> deep(0)(1)

let fromOption (n: Int) =
    match n
    |> deep
    |> Some with
        | Some(f) -> f(1)
        | None -> deep(0)(1)

let fromRecord (n: Int) =
    (let h = Holder(fn = deep(n))
    in h.fn(1))

let appliedInside (n: Int) =
    match [deep(n)] with
        | f :: _ ->
            let g = f(1)
            in g(1) + f(2)(1) - 102401
        | [] -> 0

Ashes.IO.print(num(fromList(2)(0)) + " " + num(fromOption(2)(0)) + " " + num(fromRecord(2)(0)) + " " + num(appliedInside(2)) + " " + num(2
|> fromList
|> read))

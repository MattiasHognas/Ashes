// expect: 102403 102403 102403 102403 102403 4096120
// A recursive function returns a closure over the closure its own call returned, so the closure is
// reference counted and whoever takes it releases it. Applied where it is made (`deep(2)(1)`), the
// closure answers a pair pointing at a text its environment owns; released behind the application,
// it freed the text the pair was read for afterwards. The text is 100 KB so that the freed text is
// unmapped and a plain run fails. Covered: the application as a match scrutinee, as a function's
// result, under a let the function closes, through an unannotated local function the closure
// calls, read after a thousand further allocations, and inside a loop.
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
        given (x: Int) -> (x, "")
    else
        let prev = deep(n - 1)
        in
            let text = base + num(n)
            in
                given (x: Int) ->
                    match prev(x) with
                        | (b, _) -> (b + 1, text)

let recursive local (n: Int) =
    if n == 0
    then
        given (x: Int) -> (x, "")
    else
        let prev = local(n - 1)
        in
            let text = base + num(n)
            in
                let sizeOf x = (x + 1, text)
                in
                    given (x: Int) ->
                        match prev(x) with
                            | (b, _) -> sizeOf(b)

let measure (r: (Int, Str)) =
    (let noise =
        []
        |> churn(1000)
        |> Ashes.Collection.List.length
    in
        match r with
            | (a, t) -> a + Ashes.Text.byteLength(t) + noise - 1000)

let asResult (n: Int) = deep(n)(0)

let underLet (n: Int) =
    (let f = deep(n)
    in f(0))

let scrutinee =
    match deep(2)(0) with
        | (a, t) -> a + Ashes.Text.byteLength(t)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + measure(deep(2)(0)))

Ashes.IO.print(num(scrutinee) + " " + num(2
|> asResult
|> measure) + " " + num(2
|> underLet
|> measure) + " " + num(0
|> local(2)
|> measure) + " " + num(0
|> deep(2)
|> measure) + " " + num(loop(40)(0)))

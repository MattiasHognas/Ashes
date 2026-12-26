// expect: n5op!|1000zzzzzzzzzzzz7000
// A function calls the closure a curried call builds over its own string once, then returns it
// through a generic identity: the returned copy holds its own reference, so the string is
// released when the function returns. The result runs after further allocations. Beside a used
// declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let id (text: Str) = text + ""

let viewTail (s: Str) =
    match Ashes.Text.unconsText(s) with
        | Some((_h, t)) -> t
        | None -> ""

let headCl (s: Str) =
    given (_u: Int) -> viewTail(s) + "!"

let same x = x

let noise (n: Int) = Ashes.Text.fromInt(n) + "zzzzzzzzzzzz" + Ashes.Text.fromInt(n * 7)

let keep (n: Int) =
    (let s = id("mn" + Ashes.Text.fromInt(n) + "op")
    in
        let f = headCl(s)
        in
            let v = f(0)
            in
                let g = same(f)
                in
                    if Ashes.Text.length(v) > 100
                    then headCl(v)
                    else g)

let k = keep(5)

let z =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

Ashes.IO.print(k(0) + "|" + z)

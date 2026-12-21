// expect: s1s2s3s4s5s6s7s8s9s10 1005
// A generic loop handed a fresh list returns it through a callee that keeps it in a variant; the result is read after 1,000 further allocations. Beside a used declining helper.
let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("s" + Ashes.Text.fromInt(n) :: acc)

let some xs = Some(xs)

let recursive loop n xs =
    if n == 0
    then xs
    else
        match some(xs) with
            | Some(ys) -> loop(n - 1)(ys)
            | None -> xs

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let r =
    []
    |> mk(10)
    |> loop(100)

let junk = mk(1000)([])

Ashes.IO.print(join(r)("") + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) + Ashes.Text.length(usedThunk(0))))

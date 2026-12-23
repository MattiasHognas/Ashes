// expect: used! k4,3,2,1, 1096 k4,3,2,1, 1097
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let delay f x =
    given (_u) -> f(x)

// Reads its argument through a list of its own; the caller's argument has no name.
let held f xs =
    (let kept = Ashes.Collection.List.reverse(xs)
    in
        kept
        |> delay(f)
        |> Some)

let heldPair f xs =
    (let kept = Ashes.Collection.List.reverse(xs)
    in (delay(f)(kept), delay(f)(xs)))

let readSome o =
    match o with
        | Some(f) -> f(0)
        | None -> "none"

let readBoth p =
    match p with
        | (f, g) -> f(0) + g(1)

let recursive keepHeld (n: Int) acc =
    if n == 0
    then acc
    else
        keepHeld(n - 1)(held(join(""))(churn(3)([])) :: acc)

let recursive keepBoth (n: Int) acc =
    if n == 0
    then acc
    else
        keepBoth(n - 1)(heldPair(join(""))(churn(3)([])) :: acc)

let recursive total read kept (acc: Int) =
    match kept with
        | [] -> acc
        | p :: rest ->
            total(read)(rest)(acc + Ashes.Text.byteLength(read(p)))

let round (n: Int) =
    Ashes.Text.byteLength(readSome([]
    |> churn(3)
    |> held(join(""))) + readBoth([]
    |> churn(4)
    |> heldPair(join(""))))

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(n - 1)(acc + round(n))

let kept =
    []
    |> churn(4)
    |> held(join("k"))

let sum (u: Int) =
    go(40)(u) + total(readSome)(keepHeld(12)([]))(0) + total(readBoth)(keepBoth(12)([]))(0)

Ashes.IO.print(usedThunk(Unit) + " " + readSome(kept) + " " + Ashes.Text.fromInt(sum(0)) + " " + readSome(kept) + " " + Ashes.Text.fromInt(sum(1)))

// expect: qs3b 4500
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let apply f (x: Int) = f(x)

let first xs =
    match xs with
        | [] -> ""
        | x :: _ -> x

trait Say(a) =
    | say : a -> Str

implement Say(List(Str)) =
    | say =
        given (xs) -> Ashes.Text.join("")(["q", names(xs)("")])

implement Say(Int) =
    | say =
        given (n) -> names(str(n) :: "c" :: [])("")

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.length(Say.say([str(n % 7), "b"])) + Ashes.Text.length(Say.say(n % 7)))

let recursive literal (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        literal(n - 1)(acc + Ashes.Text.length(apply(given (k) -> first([str(k), "b"]))(n % 7)))

Ashes.IO.print(Say.say([str(3), "b"]) + " " + Ashes.Text.fromInt(go(500)(0) + literal(500)(0)))

// expect: 102 1000
type T(a) =
    | L(a)
    | N(T(List(a)))

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let capture n =
    (let t = N(L([Ashes.Text.fromInt(n), "b"]))
    in
        given (k) ->
            match t with
                | N(L(xs)) -> len(xs) + k
                | _ -> 0)

let f = capture(5)

let noise = churn(1000)
in
    Ashes.IO.print(Ashes.Text.fromInt(f(100)) + " " + Ashes.Text.fromInt(len(noise)))

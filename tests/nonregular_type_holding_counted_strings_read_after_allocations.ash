// expect: 5!5!? 7# 4893 1000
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

let build s = N(N(L([[s, s + "?"]])))

let wrap s = N(L([s]))

let make n = build(Ashes.Text.fromInt(n) + "!")

let viaLet n =
    (let s = Ashes.Text.fromInt(n) + "#"
    in wrap(s))

let show t =
    match t with
        | N(N(L(xss))) ->
            match xss with
                | (a :: b :: _) :: _ -> a + b
                | _ -> "?"
        | _ -> "?"

let show1 t =
    match t with
        | N(L(a :: _)) -> a
        | _ -> "?"

let recursive collect n s acc =
    match n with
        | 0 -> acc
        | _ -> collect(n - 1)(s)(wrap(s + Ashes.Text.fromInt(n)) :: acc)

let recursive showAll ts =
    match ts with
        | [] -> 0
        | t :: r ->
            Ashes.Text.byteLength(show1(t)) + showAll(r)

let t = make(5)

let u = viaLet(7)

let many = collect(1000)(Ashes.Text.fromInt(3) + "x")([])

let noise = churn(1000)
in
    Ashes.IO.print(show(t) + " " + show1(u) + " " + Ashes.Text.fromInt(showAll(many)) + " " + Ashes.Text.fromInt(len(noise)))

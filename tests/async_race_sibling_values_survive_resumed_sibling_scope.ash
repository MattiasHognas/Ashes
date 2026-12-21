// Two tasks under Ashes.Task.race share one arena. The first resumes while the second is parked, leaves
// a scope it entered before its await, and allocates: the second task's tuple must still be intact.
// expect: 8
let recursive total =
    given (xs) ->
        given (acc) ->
            match xs with
                | [] -> acc
                | x :: rest -> total(rest)(acc + x)

let task =
    async(match await Ashes.Task.race([async(let n =
        let _ = await Ashes.Task.sleep(5)
        in 0
    in
        let s = total([7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7])(n)
        in
            let _ = await Ashes.Task.sleep(300)
            in s), async(let pair = (Ashes.Text.fromInt(4) + "1", [1, 2, 3])
    in
        let _ = await Ashes.Task.sleep(60)
        in
            match pair with
                | (s, a :: b :: c :: []) -> Ashes.Text.byteLength(s) + a + b + c
                | _ -> -100)]) with
        | Error(_) -> -2
        | Ok(winner) -> winner)

Ashes.IO.print(match Ashes.Task.run(task) with
    | Ok(n) -> n
    | Error(_) -> -1)

window.yaaraRazorpay = {
    open: function (options, dotNetRef, orderId) {
        if (!window.Razorpay) {
            alert("Razorpay checkout could not be loaded. Check your connection and try again.");
            return;
        }
        const razorpay = new window.Razorpay({
            key: options.key,
            amount: options.amount,
            currency: options.currency,
            name: options.name,
            description: options.description,
            order_id: options.order_id,
            handler: function (response) {
                dotNetRef.invokeMethodAsync(
                    "RazorpayCompleted",
                    response.razorpay_payment_id,
                    response.razorpay_order_id,
                    response.razorpay_signature,
                    orderId
                );
            },
            modal: {
                ondismiss: function () {
                    return;
                }
            },
            theme: {
                color: "#0646B5"
            }
        });
        razorpay.open();
    }
};

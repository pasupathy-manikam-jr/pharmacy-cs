import DashboardController from './DashboardController'
import PosController from './PosController'
import ShiftController from './ShiftController'
import SaleController from './SaleController'
import CustomerController from './CustomerController'
import StockController from './StockController'
import ProductImportController from './ProductImportController'
import ProductController from './ProductController'
import SupplierController from './SupplierController'
import GoodsReceiptController from './GoodsReceiptController'
import PurchaseOrderController from './PurchaseOrderController'
import PrescriptionController from './PrescriptionController'
import RegisterController from './RegisterController'
import ReportController from './ReportController'
import EInvoiceController from './EInvoiceController'
import UserController from './UserController'
import BranchController from './BranchController'
import AuditLogController from './AuditLogController'

const Pharmacy = {
    DashboardController: Object.assign(DashboardController, DashboardController),
    PosController: Object.assign(PosController, PosController),
    ShiftController: Object.assign(ShiftController, ShiftController),
    SaleController: Object.assign(SaleController, SaleController),
    CustomerController: Object.assign(CustomerController, CustomerController),
    StockController: Object.assign(StockController, StockController),
    ProductImportController: Object.assign(ProductImportController, ProductImportController),
    ProductController: Object.assign(ProductController, ProductController),
    SupplierController: Object.assign(SupplierController, SupplierController),
    GoodsReceiptController: Object.assign(GoodsReceiptController, GoodsReceiptController),
    PurchaseOrderController: Object.assign(PurchaseOrderController, PurchaseOrderController),
    PrescriptionController: Object.assign(PrescriptionController, PrescriptionController),
    RegisterController: Object.assign(RegisterController, RegisterController),
    ReportController: Object.assign(ReportController, ReportController),
    EInvoiceController: Object.assign(EInvoiceController, EInvoiceController),
    UserController: Object.assign(UserController, UserController),
    BranchController: Object.assign(BranchController, BranchController),
    AuditLogController: Object.assign(AuditLogController, AuditLogController),
}

export default Pharmacy